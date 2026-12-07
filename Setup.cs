using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("SnipForge 2.3.1 Setup")]
[assembly: AssemblyProduct("SnipForge")]
[assembly: AssemblyVersion("2.3.1.0")]

static class Setup {
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\SnipForge2");
    static readonly string App = Path.Combine(Root,"SnipForge.exe");
    static readonly string Uninstaller = Path.Combine(Root,"Uninstall.exe");
    const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SnipForge2";
    const string Startup = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [STAThread]
    static int Main(string[] args) {
        bool remove = Array.IndexOf(args,"--uninstall") >= 0;
        bool silent = Array.IndexOf(args,"--quiet") >= 0;
        if (!silent && MessageBox.Show(remove ? "Remove SnipForge 2.3.1? Your captures and preferences will be kept." :
            "Install SnipForge 2.3.1 for your Windows account?", "SnipForge 2.3.1",MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information) != DialogResult.OK) return 2;
        try {
            StopInstalledApplication();
            if (remove) Remove();
            else Install();
            if (!silent) {
                if (remove) MessageBox.Show("SnipForge 2.3.1 was removed.","SnipForge 2.3.1");
                else Process.Start(App);
            }
            return 0;
        } catch (Exception error) {
            if (silent) File.WriteAllText(Path.Combine(Path.GetTempPath(),"SnipForge-Setup-error.txt"),error.ToString());
            else MessageBox.Show(error.Message,"SnipForge 2.3.1",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
    static void StopInstalledApplication() {
        if (!File.Exists(App)) return;
        using (var signal = Process.Start(App,"--exit")) signal.WaitForExit();
        foreach (var process in Process.GetProcessesByName("SnipForge")) {
            using (process) {
                string path;
                try { path = process.MainModule.FileName; }
                catch (System.ComponentModel.Win32Exception) { continue; }
                catch (InvalidOperationException) { continue; }
                if (path.Equals(App,StringComparison.OrdinalIgnoreCase) && !process.WaitForExit(4000))
                    throw new InvalidOperationException("Exit SnipForge 2.3.1 from the system tray and run setup again.");
            }
        }
    }
    static void Install() {
        Directory.CreateDirectory(Root);
        Extract("SnipForge.exe");
        Extract("ReadText.ps1");
        File.Copy(Application.ExecutablePath,Uninstaller,true);
        MigrateHistory(); foreach (string link in Shortcuts()) CreateShortcut(link);
        using (var key = Registry.CurrentUser.CreateSubKey(Entry)) {
            key.SetValue("DisplayName","SnipForge 2.3.1");
            key.SetValue("DisplayVersion","2.3.1");
            key.SetValue("Publisher","SnipForge");
            key.SetValue("InstallLocation",Root);
            key.SetValue("DisplayIcon",App+",0");
            key.SetValue("UninstallString","\""+Uninstaller+"\" --uninstall");
            key.SetValue("QuietUninstallString","\""+Uninstaller+"\" --uninstall --quiet");
            key.SetValue("NoModify",1);
            key.SetValue("NoRepair",1);
        }
    }
    static void MigrateHistory() {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var original = Path.Combine(local,"SnipForge","History");
        var upgraded = Path.Combine(local,"SnipForge 2","History");
        var marker = Path.Combine(local,"SnipForge 2","history-imported");
        if (!Directory.Exists(original) || File.Exists(marker)) return;
        Directory.CreateDirectory(upgraded);
        foreach (var file in Directory.GetFiles(original,"*.png")) {
            var destination = Path.Combine(upgraded,Path.GetFileName(file));
            if (File.Exists(destination)) continue;
            File.Copy(file,destination);
            File.SetLastWriteTime(destination,File.GetLastWriteTime(file));
        }
        File.WriteAllText(marker,"");
    }
    static void Extract(string name) {
        var path = Path.Combine(Root,name);
        var temporary = path+".installing";
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var output = File.Create(temporary)) stream.CopyTo(output);
        if (File.Exists(path)) File.Replace(temporary,path,null);
        else File.Move(temporary,path);
    }
    static string[] Shortcuts() {
        return new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"SnipForge 2.3.1.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"SnipForge 2.3.1.lnk") };
    }
    static void CreateShortcut(string path) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        object shortcut = null;
        try {
            shortcut = shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[] { path });
            var type = shortcut.GetType();
            type.InvokeMember("TargetPath",BindingFlags.SetProperty,null,shortcut,new object[] { App });
            type.InvokeMember("WorkingDirectory",BindingFlags.SetProperty,null,shortcut,new object[] { Root });
            type.InvokeMember("IconLocation",BindingFlags.SetProperty,null,shortcut,new object[] { App+",0" });
            type.InvokeMember("Description",BindingFlags.SetProperty,null,shortcut,new object[] { "Capture, annotate, and record with SnipForge 2.3.1" });
            type.InvokeMember("Save",BindingFlags.InvokeMethod,null,shortcut,null);
        } finally {
            if (shortcut != null) Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
    }
    static void Remove() {
        foreach (string path in Shortcuts()) File.Delete(path);
        using (var key = Registry.CurrentUser.OpenSubKey(Startup,true)) if (key != null) key.DeleteValue("SnipForge2",false);
        Registry.CurrentUser.DeleteSubKeyTree(Entry,false);
        File.Delete(App);
        File.Delete(Path.Combine(Root,"ReadText.ps1"));
        if (!Application.ExecutablePath.Equals(Uninstaller,StringComparison.OrdinalIgnoreCase)) {
            File.Delete(Uninstaller);
            if (Directory.Exists(Root) && Directory.GetFileSystemEntries(Root).Length == 0) Directory.Delete(Root);
            return;
        }
        string command = "$target=Join-Path $env:LOCALAPPDATA 'Programs\\SnipForge2'; Wait-Process -Id "+
            Process.GetCurrentProcess().Id+" -ErrorAction SilentlyContinue; Remove-Item -LiteralPath (Join-Path $target 'Uninstall.exe'); "+
            "if ((Get-ChildItem -LiteralPath $target -Force | Measure-Object).Count -eq 0) { [IO.Directory]::Delete($target) }";
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -EncodedCommand "+Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command))) {
            UseShellExecute = false,CreateNoWindow = true
        });
    }
}
