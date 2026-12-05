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
        if (args.Length == 1 && File.Exists(args[0])) { RestoreMode.IsChecked=true; Add([Path.GetFullPath(args[0])]); }
        Refresh();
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
        ShowOutput.Content=T("Open output folder","باز کردن پوشهٔ خروجی");
        Separate.Content=T("Create a separate archive for each selected file","برای هر فایل انتخابی یک بسته بساز");
        Separate.IsEnabled=Inputs.Items.Count>1 && Paths.All(File.Exists);
        if (!Separate.IsEnabled) Separate.IsChecked=false;
        KeepName.Content=T("Use original name in suggested output name","استفاده از نام اصلی در نام پیشنهادی خروجی");
        RemoveOriginals.Content=T("Delete original files after full verification","حذف فایل‌های اصلی پس از بررسی کامل");
        PassLabel.Text=T("Password","رمز عبور");RepeatLabel.Text=T("Confirm password","تکرار رمز");
        ArrangeDetails();
        Details.Header=T("Operation details","جزئیات عملیات"); Cleanup.Content=T("Clean interrupted restores","پاک‌سازی بازیابی‌های نیمه‌کاره");
        Cleanup.Visibility=Recovery.Pending().Count>0 ? Visibility.Visible : Visibility.Collapsed;
        UpdatePasswordState();
        if (active==null) StatusLine.Text=T("Ready","آماده");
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
        string password = Pass.Password;
        bool valid = Creating ? ArchivePolicy.AcceptsPassword(password) : password.Length != 0;
        bool matches = !Creating || password == Repeat.Password;
        Go.IsEnabled = active == null && Form.IsEnabled && Inputs.Items.Count > 0 && valid && matches;
        if (!Creating)
            PassHint.Text = Restoring ? T("Enter the archive password to restore into a new folder.", "برای بازیابی در پوشه‌ای جدید، رمز بسته را وارد کنید.")
                                      : T("Enter the archive password to verify its contents.", "برای بررسی سلامت محتوا، رمز بسته را وارد کنید.");
        else if (!valid)
            PassHint.Text = T("Use at least 10 characters with A–Z, a–z, a number and a symbol.", "دست‌کم ۱۰ نویسه شامل حروف بزرگ و کوچک انگلیسی، عدد انگلیسی و یک علامت وارد کنید.");
        else if (!matches)
            PassHint.Text = Repeat.Password.Length == 0 ? T("Confirm your password to continue.", "برای ادامه، رمز را دوباره وارد کنید.")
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
    void Cancel(object sender,RoutedEventArgs e) => active?.Cancel();
    void ClosingWindow(object? sender, CancelEventArgs e) { if(active!=null){active.Cancel();e.Cancel=true;} }
    void CleanRecovery(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,T("Remove leftover files from interrupted restores?","فایل‌های موقت باقی‌مانده از بازیابی پاک شوند؟"),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
        var messages=new List<string>();
        foreach(var record in Recovery.Pending()) { try { messages.Add(Recovery.Clean(record)); } catch(Exception ex){messages.Add(ex.Message);} }
        Refresh();Results.Text=string.Join(Environment.NewLine,messages);Details.IsExpanded=true;
    }

    async void Run(object sender,RoutedEventArgs e)
    {
        if(active!=null || !Go.IsEnabled) return;
        string[] paths=Paths.ToArray(); string password=Pass.Password;
        bool create=Creating, restore=Restoring, separate=Separate.IsChecked==true, names=KeepName.IsChecked==true;
        bool remove=create && RemoveOriginals.IsChecked==true;
        string Name(string p)=>names ? Path.GetFileNameWithoutExtension(p) : Guid.NewGuid().ToString("N")[..16];
        string? target=null;
        ResetResult();
        if(paths.Length==0) { InputError.Text=T("Choose a file or folder.","یک فایل یا پوشه انتخاب کنید."); InputError.Visibility=Visibility.Visible; PickFiles.Focus();return; }
        if(password.Length==0) { PassError.Text=T("Enter your password.","رمز عبور را وارد کنید."); PassError.Visibility=Visibility.Visible; Pass.Focus();return; }
        if(create && password!=Repeat.Password) { RepeatError.Text=T("Passwords do not match.","تکرار رمز یکسان نیست."); RepeatError.Visibility=Visibility.Visible; Repeat.Focus();return; }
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
        if(remove && MessageBox.Show(this,T("Delete the selected source files after their archives pass verification? This bypasses the Recycle Bin.","فایل‌های منبع پس از تأیید کامل و بدون انتقال به سطل بازیافت حذف شوند؟"),Title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        using var cts=new CancellationTokenSource();active=cts;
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
            if(active!=cts) return;
            Bar.IsIndeterminate=false; Bar.Value=s.Total==0 ? 0 : 100d*s.Done/s.Total;
            string phase=s.Phase switch {"Encrypting"=>T("Encrypting","رمزنگاری"),"Restoring"=>T("Restoring","بازیابی"),_=>T("Verifying","بررسی سلامت")};
            StatusLine.Text=$"{phase}  {Bar.Value:F0}%";
        }));
        try
        {
            await Task.Run(()=>{
                void Make(string[] files,string path)
                {
                    var r=Archive.Create(files,path,password,remove,progress,cts.Token);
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
                else if(restore) messages.Add(Archive.Restore(paths[0],target!,password,progress,cts.Token));
                else {Archive.Verify(paths[0],password,progress,cts.Token);messages.Add(paths[0]);}
            });
            completed=true;
            if(target!=null) outputDirectory=restore || separate ? target : Path.GetDirectoryName(target);
            Bar.Value=100; showDetails=remove;
            outcome=messages.Any(s=>s.StartsWith("Kept:",StringComparison.Ordinal)||s.StartsWith("Kept (",StringComparison.Ordinal))
                ? T("Archive verified. Some originals were kept.","بسته تأیید شد. برخی فایل‌های اصلی باقی ماندند.") : create ? T("Archive created and verified","بسته ساخته و تأیید شد") : restore ? T("Files restored","فایل‌ها بازیابی شدند") : T("Archive verified","سلامت بسته تأیید شد");
        }
        catch(OperationCanceledException){outcome=T("Cancelled","لغو شد");showDetails=true;}
        catch(CryptographicException){outcome=T("Verification failed","بررسی سلامت ناموفق بود");passwordError=T("Incorrect password or damaged archive.","رمز عبور نادرست یا بسته آسیب‌دیده است.");messages.Add(passwordError);showDetails=true;}
        catch(Exception ex){outcome=T("Operation failed","عملیات ناموفق بود");messages.Add(ex.Message);showDetails=true;}
        finally
        {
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
            line.StartsWith("Kept: ") ? "باقی ماند — "+line[6..] :
            line.StartsWith("Kept (cancelled): ") ? "به‌دلیل لغو باقی ماند — "+line["Kept (cancelled): ".Length..] : line).ToList();
        Results.Text=string.Join(Environment.NewLine,messages);Details.IsExpanded=showDetails;StatusLine.Text=outcome;
    }
    sealed class Throttled(IProgress<Status> ui) : IProgress<Status>
    {
        readonly Stopwatch clock=Stopwatch.StartNew();
        string? last;
        public void Report(Status s) { if(last!=s.Phase || clock.ElapsedMilliseconds>=100 || s.Done==s.Total && clock.ElapsedMilliseconds>=30){last=s.Phase;clock.Restart();ui.Report(s);} }
    }
}
