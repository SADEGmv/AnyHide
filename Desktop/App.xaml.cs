using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Windows;

namespace AnyHide.Desktop;

public partial class App : Application
{
    readonly string instance = $"AnyHide.{WindowsIdentity.GetCurrent().User!.Value}.{Process.GetCurrentProcess().SessionId}";
    readonly CancellationTokenSource stopping = new();
    Mutex? primary;
    const int MaxPathBytes = 131072;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0 && e.Args[0] == BitLockerProbe.Argument)
        {
            Shutdown(BitLockerProbe.Run(e.Args));
            return;
        }
        primary = new Mutex(true, @"Local\" + instance, out bool first);
        if (!first)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", instance, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(5000);
                using var writer = new BinaryWriter(client);
                string path = e.Args.Length == 1 && File.Exists(e.Args[0]) ? Path.GetFullPath(e.Args[0]) : "";
                byte[] bytes = Encoding.UTF8.GetBytes(path);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            { MessageBox.Show("AnyHide is already running. Switch to its open window.", "AnyHide"); }
            Shutdown();
            return;
        }

        var window = new MainWindow(e.Args);
        window.Show();
        _ = Listen(window, stopping.Token);
    }

    async Task Listen(MainWindow window, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(instance, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] prefix = new byte[4];
                await server.ReadExactlyAsync(prefix, timeout.Token);
                int length = BitConverter.ToInt32(prefix);
                if (length is < 0 or > MaxPathBytes) continue;
                byte[] path = new byte[length];
                await server.ReadExactlyAsync(path, timeout.Token);
                window.Reopen(Encoding.UTF8.GetString(path));
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await Task.Delay(100); }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        stopping.Cancel();
        primary?.Dispose();
        base.OnExit(e);
    }
}
