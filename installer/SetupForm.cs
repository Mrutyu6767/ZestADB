using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ADBFileTransferSetup
{
    static class SetupProgram
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }

    public class SetupForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

        private const string SetupVersion = "3.3.0";

        private TextBox _pathBox;
        private CheckBox _desktopChk;
        private CheckBox _startMenuChk;
        private CheckBox _launchChk;
        private ProgressBar _progress;
        private Label _statusLbl;
        private Button _installBtn;
        private Button _cancelBtn;

        public SetupForm()
        {
            Text = "ZestADB v" + SetupVersion + " Setup — By-Mrutyu";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = new Size(520, 360);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(15, 17, 23);
            ForeColor = Color.FromArgb(229, 233, 240);

            try
            {
                int val = 1;
                DwmSetWindowAttribute(Handle, 20, ref val, sizeof(int));
                uint cap = (uint)ColorTranslator.ToWin32(BackColor);
                uint txt = (uint)ColorTranslator.ToWin32(ForeColor);
                DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(uint));
                DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(uint));
            }
            catch { }

            Label title = new Label
            {
                Text = "ZestADB v" + SetupVersion + " Setup",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(22, 18),
                AutoSize = true
            };
            Label sub = new Label
            {
                Text = "By-Mrutyu  •  Bundled ADB, USB drivers & Scrcpy",
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(96, 165, 250),
                Location = new Point(24, 50),
                AutoSize = true
            };

            Label pathLbl = new Label { Text = "Install location:", Location = new Point(24, 88), AutoSize = true, ForeColor = Color.FromArgb(180, 186, 200) };
            _pathBox = new TextBox
            {
                Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\ADBFileTransfer"),
                Location = new Point(24, 110),
                Width = 378,
                BackColor = Color.FromArgb(36, 40, 50),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            Button browseBtn = new Button
            {
                Text = "Browse...",
                Location = new Point(408, 108),
                Size = new Size(76, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 51, 63),
                ForeColor = Color.White
            };
            browseBtn.FlatAppearance.BorderColor = Color.FromArgb(66, 73, 89);
            browseBtn.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _pathBox.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK) _pathBox.Text = fbd.SelectedPath;
                }
            };

            _desktopChk = new CheckBox { Text = "Create Desktop shortcut", Checked = true, Location = new Point(24, 148), AutoSize = true };
            _startMenuChk = new CheckBox { Text = "Create Start Menu shortcut", Checked = true, Location = new Point(24, 174), AutoSize = true };
            _launchChk = new CheckBox { Text = "Launch ADB File Transfer after install", Checked = true, Location = new Point(24, 200), AutoSize = true };

            _statusLbl = new Label { Text = "Ready to install.", Location = new Point(24, 236), Width = 460, ForeColor = Color.FromArgb(180, 186, 200) };
            _progress = new ProgressBar { Location = new Point(24, 258), Size = new Size(460, 18), Minimum = 0, Maximum = 100 };

            _installBtn = new Button
            {
                Text = "Install",
                Location = new Point(316, 286),
                Size = new Size(88, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0, 120, 212),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += async delegate { await InstallAsync(); };

            _cancelBtn = new Button
            {
                Text = "Cancel",
                Location = new Point(410, 286),
                Size = new Size(74, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 51, 63),
                ForeColor = Color.White
            };
            _cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(66, 73, 89);
            _cancelBtn.Click += delegate { Close(); };

            Controls.AddRange(new Control[]
            {
                title, sub, pathLbl, _pathBox, browseBtn,
                _desktopChk, _startMenuChk, _launchChk,
                _statusLbl, _progress, _installBtn, _cancelBtn
            });
        }

        private async Task InstallAsync()
        {
            _installBtn.Enabled = false;
            _cancelBtn.Enabled = false;
            string installDir = _pathBox.Text.Trim();

            try
            {
                await Task.Run(delegate
                {
                    SetStatus("Stopping running instances, ADB & scrcpy...", 10);
                    foreach (string procName in new[] { "ADBFileTransfer", "adb", "scrcpy" })
                    {
                        foreach (Process p in Process.GetProcessesByName(procName))
                        {
                            try { p.Kill(); p.WaitForExit(3000); } catch { }
                        }
                    }
                    System.Threading.Thread.Sleep(350);

                    Directory.CreateDirectory(installDir);

                    SetStatus("Extracting ADB File Transfer & ADB tools...", 35);
                    Assembly asm = Assembly.GetExecutingAssembly();
                    using (Stream resStream = asm.GetManifestResourceStream("payload.zip"))
                    using (ZipArchive archive = new ZipArchive(resStream, ZipArchiveMode.Read))
                    {
                        int count = archive.Entries.Count;
                        int i = 0;
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            string dest = Path.Combine(installDir, entry.FullName);
                            string dir = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                            if (!string.IsNullOrEmpty(entry.Name))
                            {
                                using (Stream es = entry.Open())
                                using (FileStream fs = File.Create(dest))
                                {
                                    es.CopyTo(fs);
                                }
                            }
                            i++;
                            SetStatus("Extracting " + entry.Name + "...", 35 + (i * 45 / Math.Max(1, count)));
                        }
                    }

                    string exePath = Path.Combine(installDir, "ADBFileTransfer.exe");
                    string uninstPath = Path.Combine(installDir, "uninstall.bat");

                    SetStatus("Creating shortcuts...", 85);
                    if (_desktopChk.Checked)
                    {
                        string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ADB File Transfer.lnk");
                        CreateShortcut(desk, exePath, installDir);
                    }
                    if (_startMenuChk.Checked)
                    {
                        string sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), @"Programs\ADB File Transfer.lnk");
                        CreateShortcut(sm, exePath, installDir);
                    }

                    SetStatus("Registering in Windows Apps...", 95);
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ADBFileTransfer"))
                    {
                        key.SetValue("DisplayName", "ADB File Transfer (By-Mrutyu)");
                        key.SetValue("Publisher", "Mrutyu");
                        key.SetValue("DisplayVersion", SetupVersion);
                        key.SetValue("InstallLocation", installDir);
                        key.SetValue("UninstallString", "\"" + uninstPath + "\"");
                        key.SetValue("DisplayIcon", exePath);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                });

                SetStatus("Installation complete!", 100);
                if (_launchChk.Checked)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = Path.Combine(installDir, "ADBFileTransfer.exe"),
                        WorkingDirectory = installDir
                    });
                }
                else
                {
                    MessageBox.Show("ADB File Transfer installed successfully!", "Setup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Install failed: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _installBtn.Enabled = true;
                _cancelBtn.Enabled = true;
            }
        }

        private void SetStatus(string text, int pct)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string, int>(SetStatus), text, pct); return; }
            _statusLbl.Text = text;
            _progress.Value = Math.Min(100, Math.Max(0, pct));
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDir;
            shortcut.Description = "ADB File Transfer — By-Mrutyu";
            shortcut.Save();
        }
    }
}
