using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;
using AnyHide.Core;

namespace AnyHide.Desktop;

public partial class MainWindow : Window
{
    CancellationTokenSource? active;
    bool ready;
    string? outputDirectory;
    readonly SealMotion motion = new();
    public sealed record Selection(string PathValue)
    {
        public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(PathValue));
    }
    IEnumerable<string> Paths => Inputs.Items.Cast<Selection>().Select(item => item.PathValue);
    bool Fa => LanguagePicker.SelectedIndex == 1;
    bool Creating => EncryptMode.IsChecked == true;
    bool Restoring => RestoreMode.IsChecked == true;
    static readonly string Settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AnyHide","language.txt");
    string T(string en, string fa) => Fa ? fa : en;

    public MainWindow(string[] args)
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, _) => ArrangeDetails();
        LanguagePicker.SelectedIndex = 0;
        try { if (File.Exists(Settings) && File.ReadAllText(Settings) == "fa") LanguagePicker.SelectedIndex=1; }
        catch (IOException) { }
        ready = true;
        Loaded += CleanAfterInterruption;
        if (args.Length == 1 && File.Exists(args[0])) { RestoreMode.IsChecked=true; Add([Path.GetFullPath(args[0])]); }
        Refresh();
    }

    async void CleanAfterInterruption(object sender, RoutedEventArgs e)
    {
        Loaded -= CleanAfterInterruption;
        await Task.Run(() => Recovery.CleanInterruptedAsync());
        RefreshRecoveryButton();
    }

    void RefreshRecoveryButton()
    {
        try { Cleanup.Visibility = Recovery.Pending().Count > 0 ? Visibility.Visible : Visibility.Collapsed; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Cleanup.Visibility = Visibility.Visible;
        }
    }

    internal void Reopen(string path)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (active != null || !IsEnabled || !Form.IsEnabled || !File.Exists(path)) return;
        RestoreMode.IsChecked = true;
        Add([path]);
        Pass.Focus();
    }

    void Refresh()
    {
        if (!ready) return;
        FlowDirection = Fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        EncryptMode.Content=T("Encrypt","رمزنگاری"); RestoreMode.Content=T("Restore","بازیابی"); VerifyMode.Content=T("Verify","بررسی سلامت");
        string action = Creating ? T("Encrypt","رمزنگاری") : Restoring ? T("Restore","بازیابی") : T("Verify","بررسی سلامت");
        Heading.Text = Creating ? T("Encrypt files and folders","رمزنگاری فایل و پوشه") : Restoring ? T("Restore an archive","بازیابی بسته") : T("Verify an archive","بررسی سلامت بسته");
        Hint.Text = Creating ? T("Drop files or folders here, or choose them below.","فایل یا پوشه را اینجا رها یا انتخاب کنید.") : T("Choose an .Anyxh file or drop it here.","یک فایل ‎.Anyxh انتخاب کنید یا اینجا رها کنید.");
        PickFiles.Content=T("Choose files","انتخاب فایل");PickFolder.Content=T("Add folder","افزودن پوشه");ClearList.Content=T("Clear","پاک کردن فهرست");
        Stop.Content=T("Cancel","لغو"); Go.Content=action;
        CreateOptions.Visibility=PickFolder.Visibility=RepeatPane.Visibility=Creating ? Visibility.Visible : Visibility.Collapsed;
        CreateOptions.Header=T("More options","گزینه‌های بیشتر");
        HighMemoryLabel.Text=T("Argon2id at 256 MiB (requires an updated app)", "حافظهٔ ۲۵۶ مِبی‌بایتی Argon2id (نیازمند نسخهٔ جدید)");
        HighMemory.ToolTip=T("Uses four times the usual Argon2id memory. Older versions cannot open this archive.",
            "مصرف حافظهٔ Argon2id چهار برابر می‌شود. نسخه‌های قدیمی برنامه نمی‌توانند این بسته را باز کنند.");
        RestoreOptions.Visibility = Restoring ? Visibility.Visible : Visibility.Collapsed;
        StandardRestore.Content = T("Standard restore", "بازیابی عادی");
        SecureRestore.Content = T("Secure restore", "بازیابی امن");
        UpdatePolicyHint();
        ShowOutput.Content=T("Open output folder","باز کردن پوشهٔ خروجی");
        Separate.Content=T("Create a separate archive for each selected file","برای هر فایل انتخابی یک بسته بساز");
        Separate.IsEnabled=Inputs.Items.Count>1 && Paths.All(File.Exists);
        if (!Separate.IsEnabled) Separate.IsChecked=false;
        KeepName.Content=T("Use original name in suggested output name","استفاده از نام اصلی در نام پیشنهادی خروجی");
        RemoveOriginals.Content=T("Delete original files after full verification","حذف فایل‌های اصلی پس از بررسی کامل");
        MetadataHint.Visibility = Creating || Restoring ? Visibility.Visible : Visibility.Collapsed;
        MetadataHint.Text = T("Archives omit Windows permissions, timestamps, attributes and extra NTFS streams.",
            "مجوزهای ویندوز، زمان‌ها، ویژگی‌ها و جریان‌های اضافی NTFS در بسته ذخیره نمی‌شوند.");
        PassLabel.Text=T("Password","رمز عبور");RepeatLabel.Text=T("Confirm password","تکرار رمز");
        ArrangeDetails();
        Details.Header=T("Operation details","جزئیات عملیات"); Cleanup.Content=T("Clean interrupted operations","پاک‌سازی عملیات نیمه‌کاره");
        RefreshRecoveryButton();
        UpdatePasswordState();
        if (active==null) StatusLine.Text=T("Ready","آماده");
    }

    void PolicyChanged(object sender, RoutedEventArgs e)
    {
        if (ready) UpdatePolicyHint();
    }

    void UpdatePolicyHint()
    {
        PolicyHint.Text = StandardRestore.IsChecked == true
            ? T("Internal drives can be used without BitLocker. An interruption may leave readable data. USB drives require active BitLocker.",
                "روی دیسک داخلی به BitLocker نیازی نیست. با قطع عملیات ممکن است دادهٔ خوانا باقی بماند. برای حافظهٔ USB حفاظت فعال BitLocker لازم است.")
            : T("Every destination, including internal drives, requires verified, active BitLocker protection.",
                "برای همهٔ مقصدها، حتی دیسک داخلی، باید حفاظت فعال BitLocker تأیید شود.");
    }

    void ArrangeDetails()
    {
        bool alongside = Creating && ActualHeight < 860 && ActualWidth >= 680;
        System.Windows.Controls.Grid.SetColumnSpan(CreateOptions, alongside ? 1 : 2);
        System.Windows.Controls.Grid.SetColumn(DetailCard, alongside ? 1 : 0);
        System.Windows.Controls.Grid.SetColumnSpan(DetailCard, alongside ? 1 : 2);
        System.Windows.Controls.Grid.SetRow(DetailCard, alongside ? 0 : 1);
    }

    void LanguageChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!ready) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);File.WriteAllText(Settings,Fa?"fa":"en"); } catch (IOException) { }
        Refresh();
    }
    void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        var selected=Paths.ToArray();
        Inputs.Items.Clear();
        if (!Creating && selected.Length==1 && File.Exists(selected[0]) && Path.GetExtension(selected[0]).Equals(".Anyxh",StringComparison.OrdinalIgnoreCase))
            Add(selected);
        Pass.Clear(); Repeat.Clear(); RemoveOriginals.IsChecked=false;
        ResetResult(); Refresh();
    }
    void Add(IEnumerable<string> paths)
    {
        ResetResult();
        if (!Creating) Inputs.Items.Clear();
        foreach (var path in paths)
        {
            if (!(File.Exists(path) || (Creating && Directory.Exists(path)))) continue;
            if (!Creating)
            {
                try { if (!Archive.Recognizes(path)) throw new InvalidDataException(); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    InputError.Text=T("Choose a readable, supported AnyHide archive.","یک بستهٔ قابل خواندن با نسخهٔ پشتیبانی‌شده انتخاب کنید.");
                    InputError.Visibility=Visibility.Visible; break;
                }
            }
            if (!Paths.Contains(path,StringComparer.OrdinalIgnoreCase)) Inputs.Items.Add(new Selection(path));
            if (!Creating) break;
        }
        Refresh();
    }
    async Task SelectInputs(string[] paths)
    {
        if (Creating)
        {
            Form.IsEnabled = Go.IsEnabled = false;
            StatusLine.Text = T("Checking file sizes…", "در حال بررسی اندازهٔ فایل‌ها…");
            try
            {
                await Task.Run(() => Archive.ValidateSelection(paths));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                InputError.Text = T("Selection could not be added. ", "انتخاب اضافه نشد. ") + ex.Message;
                InputError.Visibility = Visibility.Visible;
                return;
            }
            finally
            {
                Form.IsEnabled = true;
                Refresh();
            }
        }
        Add(paths);
        if (Inputs.Items.Count != 0)
        {
            Pass.BringIntoView();
            Pass.Focus();
        }
    }
    async void AddFiles(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{AddToRecent=false,Multiselect=Creating,Filter=Creating?"All files|*.*":"AnyHide (*.Anyxh)|*.Anyxh|All files|*.*"};
        if(dialog.ShowDialog(this)==true) await SelectInputs(dialog.FileNames);
    }
    string? Folder(string title) { var d=new OpenFolderDialog{Title=title,AddToRecent=false}; return d.ShowDialog(this)==true ? d.FolderName : null; }
    async void AddFolder(object sender,RoutedEventArgs e) { var path=Folder(T("Select a source folder","انتخاب پوشهٔ منبع")); if(path!=null) await SelectInputs([path]); }
    void Clear(object sender,RoutedEventArgs e) { Inputs.Items.Clear(); ResetResult(); Refresh(); }
    void HideActivity()
    {
        ActivityPane.Visibility = Visibility.Collapsed;
        motion.Clear(Motion);
    }
    void ResetResult()
    {
        HideActivity();
        outputDirectory=null; ShowOutput.Visibility=Visibility.Collapsed;
        InputError.Visibility=PassError.Visibility=RepeatError.Visibility=Visibility.Collapsed;
        Results.Clear(); Details.IsExpanded=false; Bar.Value=0;
    }
    void PasswordEdited(object sender,RoutedEventArgs e)
    {
        if (!ready) return;
        PassError.Visibility=RepeatError.Visibility=Visibility.Collapsed;
        UpdatePasswordState();
    }
    void UpdatePasswordState()
    {
        using var secret = Pass.SecurePassword;
        var password = new ArchivePassword(secret);
        var quality = Creating ? ArchivePolicy.CheckPassword(password) : PasswordVerdict.Accepted;
        bool valid = Creating ? quality == PasswordVerdict.Accepted : password.Length is > 0 and <= 1024;
        using var confirmation = Creating ? Repeat.SecurePassword : null;
        bool matches = confirmation == null || password.Matches(new ArchivePassword(confirmation));
        Go.IsEnabled = active == null && Form.IsEnabled && Inputs.Items.Count > 0 && valid && matches;
        if (!Creating)
            PassHint.Text = Restoring ? T("Enter the archive password to restore into a new folder.", "برای بازیابی در پوشه‌ای جدید، رمز بسته را وارد کنید.")
                                      : T("Enter the archive password to verify its contents.", "برای بررسی سلامت محتوا، رمز بسته را وارد کنید.");
        else if (!valid)
            PassHint.Text = quality switch
            {
                PasswordVerdict.Common => T("This password is easy to guess. Choose several unrelated words.",
                    "این رمز به‌راحتی حدس زده می‌شود. چند واژهٔ نامرتبط انتخاب کنید."),
                PasswordVerdict.TooLong => T("Use at most 1,024 UTF-16 code units.", "رمز باید حداکثر ۱۰۲۴ واحد UTF-16 باشد."),
                PasswordVerdict.InvalidUnicode => T("The password contains incomplete Unicode text.", "رمز شامل نویسهٔ ناقص است."),
                _ => T("Use at least 15 characters. Several unrelated words in any language work well.",
                    "دست‌کم ۱۵ نویسه وارد کنید. می‌توانید چند واژهٔ نامرتبط فارسی یا هر زبان دیگری انتخاب کنید.")
            };
        else if (!matches)
            PassHint.Text = confirmation!.Length == 0 ? T("Confirm your password to continue.", "برای ادامه، رمز را دوباره وارد کنید.")
                                                       : T("The two passwords differ.", "دو رمز یکسان نیستند.");
        else
            PassHint.Text = T("Passwords match.", "رمزها یکسان‌اند.");
    }
    void OpenOutput(object sender,RoutedEventArgs e)
    {
        if (outputDirectory is null) return;
        try
        {
            if (!Directory.Exists(outputDirectory)) throw new DirectoryNotFoundException();
            var info=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
            info.ArgumentList.Add(outputDirectory); Process.Start(info);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        { StatusLine.Text=T("Could not open the output folder.","پوشهٔ خروجی باز نشد."); }
    }
    async void Dropped(object sender,DragEventArgs e)
    {
        if(active!=null || !Form.IsEnabled || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        if(Creating && paths.Length==1 && File.Exists(paths[0]) && Path.GetExtension(paths[0]).Equals(".Anyxh",StringComparison.OrdinalIgnoreCase)) RestoreMode.IsChecked=true;
        await SelectInputs(paths);
    }
    void Cancel(object sender, RoutedEventArgs e) => RequestCancellation();
    void RequestCancellation()
    {
        if (active == null || !Stop.IsEnabled) return;
        Stop.IsEnabled = false;
        StatusLine.Text = T("Cancelling… Any current key derivation must finish first.",
            "در حال لغو… اگر ساخت کلید در جریان است، تا پایان آن صبر کنید.");
        active.Cancel();
    }
    void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (active == null) return;
        RequestCancellation();
        e.Cancel = true;
    }
    void CleanRecovery(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,T("Remove temporary files from interrupted encryption and restore operations?",
            "فایل‌های موقت عملیات نیمه‌کارهٔ رمزنگاری و بازیابی پاک شوند؟"),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
        var messages=new List<string>();
        try
        {
            foreach (var record in Recovery.Pending())
            {
                try { messages.Add(Recovery.Clean(record)); }
                catch (Exception ex) { messages.Add(ex.Message); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { messages.Add(ex.Message); }
        Refresh();Results.Text=string.Join(Environment.NewLine,messages);Details.IsExpanded=true;
    }

    bool ChooseAnotherDestination(RestoreBlock reason, RestorePolicy policy)
    {
        string message = reason switch
        {
            RestoreBlock.Unencrypted => T(
                "This drive is unencrypted. A disconnection or power loss could leave part of the file readable.",
                "این درایو رمزنگاری نشده است. اگر اتصال یا برق قطع شود، ممکن است بخشی از فایل خوانا بماند."),
            RestoreBlock.Inactive => T(
                "BitLocker protection is suspended or encryption is incomplete.",
                "حفاظت BitLocker متوقف شده یا رمزنگاری هنوز کامل نشده است."),
            RestoreBlock.Locked => T("Unlock the drive in Windows first.", "ابتدا قفل درایو را در ویندوز باز کنید."),
            RestoreBlock.AccessDenied => T(
                "Windows denied access to the BitLocker status.",
                "ویندوز اجازهٔ بررسی وضعیت BitLocker را نداد."),
            RestoreBlock.ConsentDenied => T(
                "Permission to check BitLocker was declined.",
                "مجوز بررسی BitLocker رد شد."),
            _ => T("Destination encryption could not be verified.", "رمزنگاری مقصد تأیید نشد.")
        };
        var dialog = new RestoreWarning
        {
            Owner = this,
            FlowDirection = Fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Title = policy == RestorePolicy.Secure ? T("Secure restore", "بازیابی امن") : T("Standard restore", "بازیابی عادی")
        };
        dialog.Explanation.Text = message + "\n\n" + (policy == RestorePolicy.Secure
            ? T("Choose a drive with active BitLocker protection.", "درایوی با حفاظت فعال BitLocker انتخاب کنید.")
            : T("Choose a recognized internal drive or a drive with active BitLocker protection.",
                "یک دیسک داخلی قابل تشخیص یا درایوی با حفاظت فعال BitLocker انتخاب کنید."));
        dialog.Choose.Content = T("Choose another destination", "انتخاب مقصد دیگر");
        dialog.CancelButton.Content = T("Cancel", "لغو");
        return dialog.ShowDialog() == true;
    }

    async void Run(object sender,RoutedEventArgs e)
    {
        if(active!=null || !Go.IsEnabled) return;
        string[] paths=Paths.ToArray();
        using var snapshot = Pass.SecurePassword;
        var password = new ArchivePassword(snapshot);
        bool create=Creating, restore=Restoring, separate=Separate.IsChecked==true, names=KeepName.IsChecked==true;
        bool remove=create && RemoveOriginals.IsChecked==true;
        var kdf = HighMemory.IsChecked == true ? ArchiveKdfProfile.HighMemory : ArchiveKdfProfile.Standard;
        var policy = StandardRestore.IsChecked == true ? RestorePolicy.Standard : RestorePolicy.Secure;
        string Name(string p)=>names ? Path.GetFileNameWithoutExtension(p) : Guid.NewGuid().ToString("N")[..16];
        string? target=null;
        ResetResult();
        if(paths.Length==0) { InputError.Text=T("Choose a file or folder.","یک فایل یا پوشه انتخاب کنید."); InputError.Visibility=Visibility.Visible; PickFiles.Focus();return; }
        if(password.Length==0) { PassError.Text=T("Enter your password.","رمز عبور را وارد کنید."); PassError.Visibility=Visibility.Visible; Pass.Focus();return; }
        if(create)
        {
            using var confirmation = Repeat.SecurePassword;
            if (!password.Matches(new ArchivePassword(confirmation))) { RepeatError.Text=T("Passwords do not match.","تکرار رمز یکسان نیست."); RepeatError.Visibility=Visibility.Visible; Repeat.Focus();return; }
        }
        if(create && !separate)
        {
            var dialog=new SaveFileDialog{AddToRecent=false,Filter="AnyHide (*.Anyxh)|*.Anyxh",DefaultExt=".Anyxh",AddExtension=true,
                FileName=(paths.Length==1 ? Name(paths[0]) : names ? "Archive" : Name(paths[0]))+".Anyxh"};
            if(dialog.ShowDialog(this)!=true) return;target=dialog.FileName;
        }
        else if(create || restore)
        {
            target=Folder(T("Choose destination folder","انتخاب پوشهٔ مقصد")); if(target==null) return;
            if(restore) target=Path.Combine(target,Path.GetFileNameWithoutExtension(paths[0])+"-restored");
        }
        if (remove)
        {
            string warning = T(
                "Delete eligible originals after verification? Ordinary deletion bypasses the Recycle Bin. Copies may remain recoverable. Cancelling stops further deletions.\n\nKeep originals if you need permissions, timestamps, attributes or extra NTFS streams. The archive omits these properties.",
                "پس از تأیید بسته، اصل فایل‌های واجد شرایط حذف شود؟ حذف عادی از سطل بازیافت عبور می‌کند و ممکن است داده همچنان قابل بازیابی باشد. لغو فقط حذف‌های بعدی را متوقف می‌کند.\n\nمجوزها، زمان‌ها، ویژگی‌ها و جریان‌های اضافی NTFS در بسته ذخیره نمی‌شوند. اگر به آن‌ها نیاز دارید، اصل فایل‌ها را نگه دارید.");
            if (MessageBox.Show(this, warning, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        using var cts=new CancellationTokenSource();active=cts;
        Pass.Clear();
        Repeat.Clear();
        bool completed=false;string? passwordError=null;
        string outcome;var messages=new List<string>();bool showDetails=false;
        Form.IsEnabled=LanguagePicker.IsEnabled=Go.IsEnabled=false; Stop.IsEnabled=true; Bar.Value=0; Bar.IsIndeterminate=true;
        Results.Clear(); Details.IsExpanded=false;StatusLine.Text=T("Preparing…","در حال آماده‌سازی…");
        bool animate = SystemParameters.ClientAreaAnimation;
        bool verify = !create && !restore;
        if (verify) motion.Scanning(Motion);
        else motion.Reset(Motion, restore);
        ActivityPane.Visibility = Visibility.Visible;
        Task initialScan = verify && animate ? Task.Delay(SealMotion.ScanCycle) : Task.CompletedTask;
        var progress=new Throttled(new Progress<Status>(s=>{
            if(active!=cts || cts.IsCancellationRequested || !Stop.IsEnabled) return;
            Bar.IsIndeterminate = s.Total == 0;
            Bar.Value = s.Total == 0 ? 0 : 100d * s.Done / s.Total;
            string phase = s.Phase switch
            {
                "Encrypting" => T("Encrypting", "رمزنگاری"),
                "Restoring" => T("Restoring", "بازیابی"),
                "CheckingRestore" => T("Checking restored files", "بررسی فایل‌های بازیابی‌شده"),
                "Finalizing" => T("Saving archive", "ذخیرهٔ بسته"),
                "Publishing" => T("Finalizing output", "نهایی‌سازی خروجی"),
                "CheckingFinal" => T("Checking saved archive", "بررسی بستهٔ ذخیره‌شده"),
                "Removing" => T("Checking originals for deletion", "بررسی اصل فایل‌ها برای حذف"),
                _ => T("Verifying", "بررسی سلامت")
            };
            StatusLine.Text = s.Total == 0 ? phase : $"{phase}  {Bar.Value:F0}%";
        }));
        try
        {
            if (restore)
            {
                while (true)
                {
                    try
                    {
                        messages.Add(await Task.Run(() =>
                            BitLockerProbe.Restore(paths[0], target!, password, progress, cts.Token, policy)));
                        break;
                    }
                    catch (RestoreBlockedException blocked)
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        if (!ChooseAnotherDestination(blocked.Reason, policy)) throw new OperationCanceledException();
                        string? folder = Folder(T("Choose destination folder", "انتخاب پوشهٔ مقصد"));
                        if (folder == null) throw new OperationCanceledException();
                        target = Path.Combine(folder, Path.GetFileNameWithoutExtension(paths[0]) + "-restored");
                    }
                }
            }
            else await Task.Run(()=>{
                void Make(string[] files,string path)
                {
                    var r=Archive.CreateCore(files,path,password,remove,progress,cts.Token,kdf);
                    messages.Add(r.Output);messages.AddRange(r.RemovalReport);
                }
                if(create && separate)
                {
                    var outputs=paths.Select(p=>Path.Combine(target!,Name(p)+".Anyxh")).ToArray();
                    if(outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=outputs.Length || outputs.Any(p=>File.Exists(p)||Directory.Exists(p)))
                        throw new IOException("Output names conflict. Choose an empty destination or turn off original names.");
                    for(int i=0;i<paths.Length;i++) {cts.Token.ThrowIfCancellationRequested();Make([paths[i]],outputs[i]);}
                }
                else if(create) Make(paths,target!);
                else {Archive.VerifyCore(paths[0],password,progress,cts.Token);messages.Add(paths[0]);}
            });
            completed=true;
            if(target!=null) outputDirectory=restore || separate ? target : Path.GetDirectoryName(target);
            Bar.Value=100; showDetails=remove;
            outcome=messages.Any(s=>s.StartsWith("Kept (cancelled):",StringComparison.Ordinal))
                ? T("Archive created. Further deletions cancelled.", "بسته ساخته شد. ادامهٔ حذف فایل‌ها لغو شد.")
                : messages.Any(s=>s.StartsWith("Kept:",StringComparison.Ordinal))
                ? T("Archive verified. Some originals were kept.","بسته تأیید شد. برخی فایل‌های اصلی باقی ماندند.") : create ? T("Archive created and verified","بسته ساخته و تأیید شد") : restore ? T("Files restored","فایل‌ها بازیابی شدند") : T("Archive verified","سلامت بسته تأیید شد");
        }
        catch(OperationCanceledException){outcome=T("Cancelled","لغو شد");showDetails=true;}
        catch(CryptographicException){outcome=T("Verification failed","بررسی سلامت ناموفق بود");passwordError=T("Incorrect password or damaged archive.","رمز عبور نادرست یا بسته آسیب‌دیده است.");messages.Add(passwordError);showDetails=true;}
        catch (Exception ex) when (ex is ArchiveMemoryException or OutOfMemoryException)
        {
            outcome = T("Insufficient memory", "حافظه کافی نیست");
            messages.Add(T("Free memory and try again. Opening an archive requires its original memory setting.",
                "کمی حافظه آزاد کنید و دوباره تلاش کنید. باز کردن بسته به همان میزان حافظهٔ انتخاب‌شده هنگام ساخت نیاز دارد."));
            showDetails = true;
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 112 or 39)
        {
            outcome = T("Disk full", "فضای ذخیره‌سازی پر است");
            messages.Add(T("Free space on the destination and system drives, then try again.",
                "روی دیسک مقصد و دیسک ویندوز فضای کافی آزاد کنید و دوباره تلاش کنید."));
            showDetails = true;
        }
        catch(Exception ex){outcome=T("Operation failed","عملیات ناموفق بود");messages.Add(ex.Message);showDetails=true;}
        finally
        {
            snapshot.Dispose();
            Stop.IsEnabled = false;
            Bar.IsIndeterminate = false;
            if (animate && !cts.IsCancellationRequested)
            {
                if (verify) await initialScan;
                else if (completed)
                {
                    motion.Complete(Motion, create);
                    await Task.Delay(TimeSpan.FromMilliseconds(520));
                }
            }
            HideActivity();
            active=null;Form.IsEnabled=LanguagePicker.IsEnabled=Go.IsEnabled=true;
            Pass.Clear();Repeat.Clear();RemoveOriginals.IsChecked=false; Refresh();
        }
        if(passwordError!=null) { PassError.Text=passwordError;PassError.Visibility=Visibility.Visible;Pass.Focus(); }
        if(outputDirectory!=null) ShowOutput.Visibility=Visibility.Visible;
        if(Fa) messages=messages.Select(line=>line.StartsWith("Deleted: ") ? "حذف شد — "+line[9..] :
            line.StartsWith("Kept: ") ? "باقی ماند — "+LocalizeRetention(line[6..]) :
            line.StartsWith("Kept (cancelled): ") ? "به‌دلیل لغو باقی ماند — "+line["Kept (cancelled): ".Length..] : line).ToList();
        Results.Text=string.Join(Environment.NewLine,messages);Details.IsExpanded=showDetails;StatusLine.Text=outcome;
    }
    static string LocalizeRetention(string detail)
    {
        int separator = detail.LastIndexOf(" — ", StringComparison.Ordinal);
        if (separator < 0) return detail;
        string reason = detail[(separator + 3)..];
        string translated = reason switch
        {
            VerifiedRemoval.ArchiveUnavailable => "بستهٔ تأییدشده دیگر در مقصد انتخاب‌شده در دسترس نیست.",
            VerifiedRemoval.ExtraStreams => "فایل جریان‌های دادهٔ اضافی NTFS دارد.",
            VerifiedRemoval.CustomPermissions => "فایل مجوزهای دسترسی اختصاصی دارد.",
            VerifiedRemoval.ChangedMetadata => "زمان ویرایش یا ویژگی‌های فایل تغییر کرده است.",
            VerifiedRemoval.ProtectedFile => "فایل سیستمی، فقط‌خواندنی یا رمزنگاری‌شدهٔ ویندوز است.",
            _ => reason
        };
        return detail[..(separator + 3)] + translated;
    }

    sealed class Throttled(IProgress<Status> ui) : IProgress<Status>
    {
        readonly Stopwatch clock=Stopwatch.StartNew();
        string? last;
        public void Report(Status s) { if(last!=s.Phase || clock.ElapsedMilliseconds>=100 || s.Done==s.Total && clock.ElapsedMilliseconds>=30){last=s.Phase;clock.Restart();ui.Report(s);} }
    }
}
