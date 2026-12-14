using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using AnyHide.Core;
using Microsoft.Win32.SafeHandles;

namespace AnyHide.Desktop;

// The main process owns the files. A separate process can read the status of
// one volume twice, before staging and before publishing the recovered folder.
internal sealed class BitLockerProbe(CancellationToken cancellation) : IDisposable
{
    internal const string Argument = "--check-bitlocker";
    private const string PipePrefix = "AnyHide.BitLocker.";
    private const byte QueryStatus = 1;
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(15);
    private NamedPipeServerStream? pipe;
    private string? boundVolume;

    internal static string Restore(string archive, string destination, ArchivePassword password, IProgress<Status>? progress,
        CancellationToken token, RestorePolicy policy)
    {
        using var probe = new BitLockerProbe(token);
        return Archive.RestoreCore(archive, destination, password, RestoreDestination.Resolve, probe.Read,
            policy, LocalStorage.IsInternal, progress, token);
    }

    private VolumeProtection Read(string resolved)
    {
        if (pipe == null)
        {
            try { return RestoreDestination.Read(resolved); }
            catch (RestoreBlockedException ex) when (ex.Reason == RestoreBlock.AccessDenied) { }
        }

        string volume = RestoreDestination.VolumeRoot(resolved);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (pipe == null) Connect(volume, timeout);
            if (boundVolume != volume) throw new RestoreBlockedException(RestoreBlock.Unknown);

            timeout.CancelAfter(ResponseTimeout);
            byte[] response = new byte[1];
            pipe!.WriteAsync(new byte[] { QueryStatus }, timeout.Token).AsTask().GetAwaiter().GetResult();
            pipe.ReadExactlyAsync(response, timeout.Token).AsTask().GetAwaiter().GetResult();
            if (response[0] == 0) return new VolumeProtection(1, 1, 0);
            var reason = (RestoreBlock)(response[0] - 1);
            throw new RestoreBlockedException(Enum.IsDefined(reason) && reason != RestoreBlock.ConsentDenied
                ? reason : RestoreBlock.Unknown);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            throw new RestoreBlockedException(RestoreBlock.ConsentDenied);
        }
        catch (RestoreBlockedException) { throw; }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or Win32Exception or UnauthorizedAccessException)
        {
            cancellation.ThrowIfCancellationRequested();
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        }
    }

    private void Connect(string volume, CancellationTokenSource timeout)
    {
        string? executable = Environment.ProcessPath;
        if (!string.Equals(Path.GetFileName(executable), "AnyHide.exe", StringComparison.OrdinalIgnoreCase))
            throw new RestoreBlockedException(RestoreBlock.AccessDenied);

        string session = Guid.NewGuid().ToString("N");
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        // Also supports entering credentials for a different administrator at the UAC prompt.
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        security.AddAccessRule(new PipeAccessRule(admins, PipeAccessRights.FullControl, AccessControlType.Allow));
        pipe = NamedPipeServerStreamAcl.Create(PipePrefix + session, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);

        var start = new ProcessStartInfo(executable!)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.SystemDirectory
        };
        start.ArgumentList.Add(Argument);
        start.ArgumentList.Add(session);
        start.ArgumentList.Add(volume.Substring(11, 36));
        using var helper = Process.Start(start) ?? throw new RestoreBlockedException(RestoreBlock.AccessDenied);

        // Start the connection deadline only after the user responds to UAC.
        timeout.CancelAfter(ResponseTimeout);
        pipe.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) || pid != helper.Id)
            throw new RestoreBlockedException(RestoreBlock.Unknown);
        boundVolume = volume;
    }

    internal static int Run(string[] args)
    {
        if (args.Length != 3 || !Guid.TryParseExact(args[1], "N", out Guid session) ||
            !Guid.TryParseExact(args[2], "D", out Guid volumeId)) return 2;
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 2;

        string volume = $@"\\?\Volume{{{volumeId:D}}}\";
        try
        {
            // The unprivileged pipe server must never be able to impersonate this process.
            using var client = new NamedPipeClientStream(".", PipePrefix + session.ToString("N"),
                PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification);
            client.Connect((int)ResponseTimeout.TotalMilliseconds);
            for (int query = 0; query < 2; query++)
            {
                if (client.ReadByte() != QueryStatus) break;
                byte result = 0;
                try { RestoreDestination.Read(volume).RequireProtected(); }
                catch (RestoreBlockedException ex) { result = (byte)(1 + (int)ex.Reason); }
                client.WriteByte(result);
                if (result != 0) break;
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    public void Dispose() => pipe?.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}
