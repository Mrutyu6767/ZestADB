using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ADBFileTransfer
{
    public static class ExplorerContextMenuHelper
    {
        private const string FileKey = @"Software\Classes\*\shell\ZestADBSend";
        private const string DirKey = @"Software\Classes\Directory\shell\ZestADBSend";

        public static bool IsRegistered()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(FileKey))
                {
                    return k != null;
                }
            }
            catch { return false; }
        }

        public static void Register()
        {
            string exe = Application.ExecutablePath;
            string cmd = "\"" + exe + "\" --send \"%1\"";
            foreach (string sub in new[] { FileKey, DirKey })
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(sub))
                {
                    k.SetValue("", "Send to Phone (ZestADB)");
                    k.SetValue("Icon", exe);
                }
                using (RegistryKey ck = Registry.CurrentUser.CreateSubKey(sub + @"\command"))
                {
                    ck.SetValue("", cmd);
                }
            }
        }

        public static void Unregister()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(FileKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(DirKey, false); } catch { }
        }
    }

    public class QuickSendForm : Form
    {
        private readonly string _targetPath;
        private readonly AdbClient _adb = new AdbClient();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private Label _statusLbl;
        private ExpressiveProgressBar _bar;

        public QuickSendForm(string targetPath)
        {
            _targetPath = targetPath;
            Text = "ZestADB — Send to Phone";
            Size = new Size(440, 165);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            BackColor = Color.FromArgb(24, 26, 34);
            ForeColor = Color.FromArgb(232, 234, 242);
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _statusLbl = new Label
            {
                Text = "Connecting to phone...",
                Location = new Point(18, 18),
                Width = 390,
                Height = 26
            };
            _bar = new ExpressiveProgressBar
            {
                Location = new Point(18, 52),
                Size = new Size(390, 14),
                IsIndeterminate = true
            };
            Button cancelBtn = new Button
            {
                Text = "Cancel",
                Location = new Point(328, 84),
                Size = new Size(80, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(43, 46, 59),
                ForeColor = Color.White
            };
            cancelBtn.Click += delegate { _cts.Cancel(); Close(); };
            Controls.AddRange(new Control[] { _statusLbl, _bar, cancelBtn });
            Shown += async delegate { await RunSendAsync(); };
        }

        private async Task RunSendAsync()
        {
            try
            {
                if (!File.Exists(_targetPath) && !Directory.Exists(_targetPath))
                {
                    MessageBox.Show("Path not found:\n" + _targetPath, "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Close();
                    return;
                }
                List<AdbDevice> devs = await _adb.GetDevicesAsync(_cts.Token);
                AdbDevice active = null;
                foreach (AdbDevice d in devs)
                {
                    if (d.State == "device") { active = d; break; }
                }
                if (active == null)
                {
                    MessageBox.Show("No connected Android device found.\nEnable USB Debugging and plug in your phone.", "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Close();
                    return;
                }

                string name = Path.GetFileName(_targetPath.TrimEnd('\\', '/'));
                _statusLbl.Text = "Sending " + name + " -> /sdcard/Download...";
                AdbResult res = await _adb.PushAsync(active.Serial, _targetPath, "/sdcard/Download", null, _cts.Token);
                _bar.IsIndeterminate = false;
                if (res.ExitCode == 0)
                {
                    _bar.Value = 100;
                    _statusLbl.Text = "Sent " + name + " successfully!";
                    await Task.Delay(900);
                    Close();
                }
                else
                {
                    MessageBox.Show("Send failed (exit " + res.ExitCode + "):\n" + res.StdErr, "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    Close();
                }
            }
            catch (OperationCanceledException) { Close(); }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message, "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }
    }

    public class LogcatForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private Process _proc;
        private bool _paused = false;
        private readonly List<string> _lines = new List<string>();
        private readonly Queue<string> _pendingLines = new Queue<string>();
        private readonly object _pendingLock = new object();
        private System.Windows.Forms.Timer _flushTimer;
        private ComboBox _levelCombo;
        private TextBox _searchBox;
        private TextBox _logView;
        private Button _pauseBtn;

        public LogcatForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "ADB Logcat & Crash Catcher — " + serial;
            Size = new Size(980, 620);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Panel top = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(10, 8, 10, 6) };
            _levelCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(10, 10), Width = 175 };
            _levelCombo.Items.AddRange(new object[] { "All Logs", "Errors & Fatal (E/F)", "Fatal / Crash Only", "AndroidRuntime" });
            _levelCombo.SelectedIndex = 0;
            _levelCombo.SelectedIndexChanged += delegate { RefreshView(); };

            _searchBox = new TextBox { Location = new Point(195, 11), Width = 220 };
            _searchBox.TextChanged += delegate { RefreshView(); };

            _pauseBtn = new Button { Text = "Pause", Location = new Point(425, 9), Width = 74, Height = 27, FlatStyle = FlatStyle.Flat };
            _pauseBtn.Click += delegate
            {
                _paused = !_paused;
                _pauseBtn.Text = _paused ? "Resume" : "Pause";
            };

            Button clearBtn = new Button { Text = "Clear", Location = new Point(505, 9), Width = 68, Height = 27, FlatStyle = FlatStyle.Flat };
            clearBtn.Click += delegate { _lines.Clear(); _logView.Clear(); };

            Button dmesgBtn = new Button { Text = "Grab dmesg/pstore", Location = new Point(580, 9), Width = 138, Height = 27, FlatStyle = FlatStyle.Flat };
            dmesgBtn.Click += async delegate { await GrabKernelLogsAsync(); };

            Button saveBtn = new Button { Text = "Save Bootloop Zip", Location = new Point(726, 9), Width = 136, Height = 27, FlatStyle = FlatStyle.Flat };
            saveBtn.Click += async delegate { await SaveBootloopZipAsync(); };

            top.Controls.AddRange(new Control[] { _levelCombo, _searchBox, _pauseBtn, clearBtn, dmesgBtn, saveBtn });

            _logView = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font("Consolas", 9f),
                BackColor = dark ? Color.FromArgb(14, 15, 20) : Color.FromArgb(248, 250, 253),
                ForeColor = dark ? Color.FromArgb(220, 224, 232) : Color.FromArgb(28, 32, 40),
                BorderStyle = BorderStyle.None
            };

            Controls.Add(_logView);
            Controls.Add(top);

            _levelCombo.BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White;
            _levelCombo.ForeColor = ForeColor;
            _searchBox.BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White;
            _searchBox.ForeColor = ForeColor;
            foreach (Button b in new[] { _pauseBtn, clearBtn, dmesgBtn, saveBtn })
            {
                b.BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248);
                b.ForeColor = ForeColor;
            }

            Shown += delegate { StartLogcat(); };
            FormClosing += delegate { StopLogcat(); };
        }

        private void StartLogcat()
        {
            _flushTimer = new System.Windows.Forms.Timer { Interval = 150 };
            _flushTimer.Tick += delegate { FlushPendingLines(); };
            _flushTimer.Start();

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = _adb.AdbPath,
                    Arguments = "-s \"" + _serial + "\" logcat -v threadtime -T 150",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                _proc = new Process { StartInfo = psi };
                _proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null || _paused) return;
                    lock (_pendingLock)
                    {
                        if (_pendingLines.Count < 2000) _pendingLines.Enqueue(e.Data);
                    }
                };
                _proc.Start();
                _proc.BeginOutputReadLine();
            }
            catch (Exception ex)
            {
                _logView.AppendText("Failed to start logcat: " + ex.Message + Environment.NewLine);
            }
        }

        private void FlushPendingLines()
        {
            if (IsDisposed || _paused) return;
            List<string> batch = null;
            lock (_pendingLock)
            {
                if (_pendingLines.Count == 0) return;
                batch = new List<string>(_pendingLines.Count);
                while (_pendingLines.Count > 0) batch.Add(_pendingLines.Dequeue());
            }

            StringBuilder sb = new StringBuilder();
            foreach (string line in batch)
            {
                _lines.Add(line);
                if (MatchesFilter(line)) sb.AppendLine(line);
            }
            if (_lines.Count > 3000) _lines.RemoveRange(0, _lines.Count - 2500);

            if (sb.Length > 0)
            {
                if (_logView.TextLength > 120000)
                {
                    RefreshView();
                    return;
                }
                _logView.AppendText(sb.ToString());
            }
        }

        private void StopLogcat()
        {
            try
            {
                if (_flushTimer != null) { _flushTimer.Stop(); _flushTimer.Dispose(); }
                if (_proc != null)
                {
                    try { _proc.CancelOutputRead(); } catch { }
                    if (!_proc.HasExited) _proc.Kill();
                    _proc.Dispose();
                }
            }
            catch { }
        }

        private bool MatchesFilter(string line)
        {
            int lvl = _levelCombo.SelectedIndex;
            if (lvl == 1 && line.IndexOf(" E ", StringComparison.Ordinal) < 0 && line.IndexOf(" F ", StringComparison.Ordinal) < 0) return false;
            if (lvl == 2 && line.IndexOf(" F ", StringComparison.Ordinal) < 0 && line.IndexOf("FATAL", StringComparison.OrdinalIgnoreCase) < 0 && line.IndexOf("CRASH", StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (lvl == 3 && line.IndexOf("AndroidRuntime", StringComparison.OrdinalIgnoreCase) < 0) return false;
            string q = (_searchBox.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(q) && line.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        private void RefreshView()
        {
            StringBuilder sb = new StringBuilder();
            foreach (string l in _lines)
            {
                if (MatchesFilter(l)) sb.AppendLine(l);
            }
            _logView.Text = sb.ToString();
            _logView.SelectionStart = _logView.TextLength;
            _logView.ScrollToCaret();
        }

        private async Task GrabKernelLogsAsync()
        {
            AdbResult dm = await _adb.RunAsync("-s \"" + _serial + "\" shell dmesg", null, CancellationToken.None);
            AdbResult ps = await _adb.RunAsync("-s \"" + _serial + "\" shell \"ls /sys/fs/pstore 2>/dev/null; cat /sys/fs/pstore/* 2>/dev/null\"", null, CancellationToken.None);
            _paused = true;
            _pauseBtn.Text = "Resume";
            _logView.Text = "=== DMESG ===\r\n" + dm.StdOut + "\r\n=== PSTORE ===\r\n" + ps.StdOut;
        }

        private async Task SaveBootloopZipAsync()
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "ZIP Archive (*.zip)|*.zip";
                sfd.FileName = "zestadb_logs_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip";
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                string tmpDir = Path.Combine(Path.GetTempPath(), "zestadb_log_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmpDir);
                try
                {
                    File.WriteAllLines(Path.Combine(tmpDir, "logcat.txt"), _lines.ToArray());
                    AdbResult dm = await _adb.RunAsync("-s \"" + _serial + "\" shell dmesg", null, CancellationToken.None);
                    File.WriteAllText(Path.Combine(tmpDir, "dmesg.txt"), dm.StdOut ?? "");
                    AdbResult ps = await _adb.RunAsync("-s \"" + _serial + "\" shell \"cat /sys/fs/pstore/* 2>/dev/null\"", null, CancellationToken.None);
                    File.WriteAllText(Path.Combine(tmpDir, "pstore.txt"), ps.StdOut ?? "");
                    if (File.Exists(sfd.FileName)) File.Delete(sfd.FileName);
                    ZipFile.CreateFromDirectory(tmpDir, sfd.FileName);
                    MessageBox.Show("Saved bootloop log archive:\n" + sfd.FileName, "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                finally
                {
                    try { Directory.Delete(tmpDir, true); } catch { }
                }
            }
        }
    }

    public class AppManagerForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private ComboBox _filterCombo;
        private TextBox _searchBox;
        private DoubleBufferedListView _list;
        private Label _statusLbl;
        private ImageList _appIcons;
        private readonly List<string[]> _allPackages = new List<string[]>();

        public AppManagerForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "ADB App & Debloat Manager — " + serial;
            Size = new Size(820, 560);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            _appIcons = new ImageList { ImageSize = new Size(18, 18), ColorDepth = ColorDepth.Depth32Bit };
            _appIcons.Images.Add(DrawAppBadge(Color.FromArgb(61, 220, 132))); // 0: User App
            _appIcons.Images.Add(DrawAppBadge(Color.FromArgb(100, 160, 248))); // 1: System App

            Panel top = new Panel { Dock = DockStyle.Top, Height = 46 };
            _filterCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(10, 10), Width = 165 };
            _filterCombo.Items.AddRange(new object[] { "User Apps (-3)", "System Apps (-s)", "Disabled Apps (-d)", "All Apps" });
            _filterCombo.SelectedIndex = 0;
            _filterCombo.SelectedIndexChanged += async delegate { await LoadPackagesAsync(); };

            _searchBox = new TextBox { Location = new Point(185, 11), Width = 240 };
            _searchBox.TextChanged += delegate { RenderPackages(); };

            Button refreshBtn = new Button { Text = "Refresh", Location = new Point(435, 9), Width = 78, Height = 27, FlatStyle = FlatStyle.Flat };
            refreshBtn.Click += async delegate { await LoadPackagesAsync(); };

            top.Controls.AddRange(new Control[] { _filterCombo, _searchBox, refreshBtn });

            _list = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                SmallImageList = _appIcons,
                BackColor = dark ? Color.FromArgb(23, 24, 31) : Color.White,
                ForeColor = ForeColor
            };
            _list.Columns.Add("Package Name", 340);
            _list.Columns.Add("APK Path", 420);

            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 64 };
            Button disableBtn = new Button { Text = "Disable", Location = new Point(10, 8), Width = 86, Height = 30, FlatStyle = FlatStyle.Flat };
            disableBtn.Click += async delegate { await RunOnCheckedAsync("pm disable-user --user 0 {0}", "Disabled"); };

            Button enableBtn = new Button { Text = "Enable", Location = new Point(102, 8), Width = 86, Height = 30, FlatStyle = FlatStyle.Flat };
            enableBtn.Click += async delegate { await RunOnCheckedAsync("pm enable {0}", "Enabled"); };

            Button uninstallBtn = new Button { Text = "Uninstall (user 0)", Location = new Point(194, 8), Width = 132, Height = 30, FlatStyle = FlatStyle.Flat };
            uninstallBtn.Click += async delegate
            {
                if (MessageBox.Show("Uninstall checked package(s) for user 0?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    await RunOnCheckedAsync("pm uninstall -k --user 0 {0}", "Uninstalled");
            };

            Button pullApkBtn = new Button { Text = "Pull APK", Location = new Point(332, 8), Width = 92, Height = 30, FlatStyle = FlatStyle.Flat };
            pullApkBtn.Click += async delegate { await PullCheckedApksAsync(); };

            _statusLbl = new Label { Text = "Loading...", Location = new Point(10, 42), Width = 780, Height = 20 };
            bottom.Controls.AddRange(new Control[] { disableBtn, enableBtn, uninstallBtn, pullApkBtn, _statusLbl });

            _filterCombo.BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White;
            _filterCombo.ForeColor = ForeColor;
            _searchBox.BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White;
            _searchBox.ForeColor = ForeColor;
            foreach (Button b in new[] { refreshBtn, disableBtn, enableBtn, uninstallBtn, pullApkBtn })
            {
                b.BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248);
                b.ForeColor = ForeColor;
            }

            Controls.Add(_list);
            Controls.Add(bottom);
            Controls.Add(top);
            Shown += async delegate { await LoadPackagesAsync(); };
        }

        private static Bitmap DrawAppBadge(Color c)
        {
            Bitmap bmp = new Bitmap(18, 18);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (SolidBrush br = new SolidBrush(c))
                using (System.Drawing.Drawing2D.GraphicsPath p = RoundedPanel.CreateRoundRect(new Rectangle(2, 2, 13, 13), 4))
                {
                    g.FillPath(br, p);
                }
                using (SolidBrush dot = new SolidBrush(Color.White))
                {
                    g.FillEllipse(dot, 6, 6, 5, 5);
                }
            }
            return bmp;
        }

        private async Task LoadPackagesAsync()
        {
            _statusLbl.Text = "Loading packages...";
            string flag = "-3";
            if (_filterCombo.SelectedIndex == 1) flag = "-s";
            else if (_filterCombo.SelectedIndex == 2) flag = "-d";
            else if (_filterCombo.SelectedIndex == 3) flag = "";

            AdbResult res = await _adb.RunAsync("-s \"" + _serial + "\" shell pm list packages -f " + flag, null, CancellationToken.None);
            _allPackages.Clear();
            foreach (string raw in (res.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (!line.StartsWith("package:")) continue;
                string body = line.Substring(8);
                int eq = body.LastIndexOf('=');
                if (eq > 0)
                {
                    _allPackages.Add(new[] { body.Substring(eq + 1), body.Substring(0, eq) });
                }
            }
            _allPackages.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
            RenderPackages();
        }

        private void RenderPackages()
        {
            string q = (_searchBox.Text ?? "").Trim();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (string[] p in _allPackages)
            {
                if (!string.IsNullOrEmpty(q) && p[0].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                int iconIdx = p[1].StartsWith("/data/app", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                ListViewItem item = new ListViewItem(p[0], iconIdx);
                item.SubItems.Add(p[1]);
                item.Tag = p;
                _list.Items.Add(item);
            }
            _list.EndUpdate();
            _statusLbl.Text = _list.Items.Count + " package(s) listed.";
        }

        private async Task RunOnCheckedAsync(string cmdTemplate, string verb)
        {
            List<string> pkgs = new List<string>();
            foreach (ListViewItem item in _list.CheckedItems) pkgs.Add(item.Text);
            if (pkgs.Count == 0 && _list.SelectedItems.Count > 0) pkgs.Add(_list.SelectedItems[0].Text);
            if (pkgs.Count == 0) return;

            foreach (string pkg in pkgs)
            {
                await _adb.RunAsync("-s \"" + _serial + "\" shell " + string.Format(cmdTemplate, pkg), null, CancellationToken.None);
            }
            _statusLbl.Text = verb + " " + pkgs.Count + " package(s).";
            await LoadPackagesAsync();
        }

        private async Task PullCheckedApksAsync()
        {
            List<string[]> targets = new List<string[]>();
            foreach (ListViewItem item in _list.CheckedItems) targets.Add((string[])item.Tag);
            if (targets.Count == 0 && _list.SelectedItems.Count > 0) targets.Add((string[])_list.SelectedItems[0].Tag);
            if (targets.Count == 0) return;

            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                if (fbd.ShowDialog(this) != DialogResult.OK) return;
                foreach (string[] t in targets)
                {
                    string outApk = Path.Combine(fbd.SelectedPath, t[0] + ".apk");
                    await _adb.RunAsync("-s \"" + _serial + "\" pull \"" + t[1] + "\" \"" + outApk + "\"", null, CancellationToken.None);
                }
                _statusLbl.Text = "Pulled " + targets.Count + " APK(s) to " + fbd.SelectedPath;
            }
        }
    }

    public class ScrcpyForm : Form
    {
        private readonly string _serial;
        private TextBox _pathBox;
        private ComboBox _presetCombo;
        private CheckBox _stayAwake;
        private CheckBox _screenOff;
        private CheckBox _alwaysOnTop;
        private CheckBox _noAudio;

        public ScrcpyForm(string serial, bool dark)
        {
            _serial = serial;
            Text = "Scrcpy Control Center — " + serial;
            Size = new Size(500, 320);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lblPath = new Label { Text = "scrcpy.exe path (bundled):", Location = new Point(16, 16), AutoSize = true };
            _pathBox = new TextBox { Location = new Point(16, 40), Width = 370, Text = FindScrcpyPath() };
            Button browseBtn = new Button { Text = "Browse", Location = new Point(394, 38), Width = 76, Height = 26, FlatStyle = FlatStyle.Flat };
            browseBtn.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = "scrcpy.exe|scrcpy.exe|All Files|*.*" })
                {
                    if (ofd.ShowDialog(this) == DialogResult.OK) _pathBox.Text = ofd.FileName;
                }
            };

            Label lblPreset = new Label { Text = "Mirroring Preset:", Location = new Point(16, 78), AutoSize = true };
            _presetCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(16, 102), Width = 454 };
            _presetCombo.Items.AddRange(new object[]
            {
                "Standard (Balanced)",
                "120 FPS Smooth (--max-fps=120 --video-bit-rate=16M)",
                "Low-Latency Gaming (--max-fps=90 --video-bit-rate=8M)",
                "Audio Only (--no-video)",
                "Wireless / Low Bandwidth (--max-size=1024 --video-bit-rate=4M)"
            });
            _presetCombo.SelectedIndex = 0;

            _stayAwake = new CheckBox { Text = "Stay Awake (-w)", Location = new Point(16, 144), AutoSize = true, Checked = true };
            _screenOff = new CheckBox { Text = "Turn Screen Off (-S)", Location = new Point(160, 144), AutoSize = true };
            _alwaysOnTop = new CheckBox { Text = "Always on Top", Location = new Point(16, 174), AutoSize = true };
            _noAudio = new CheckBox { Text = "Disable Audio (--no-audio)", Location = new Point(160, 174), AutoSize = true };

            Button launchBtn = new Button
            {
                Text = "Launch scrcpy",
                Location = new Point(330, 224),
                Size = new Size(140, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            launchBtn.Click += delegate { LaunchScrcpy(); };

            _pathBox.BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White;
            _pathBox.ForeColor = ForeColor;
            _presetCombo.BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White;
            _presetCombo.ForeColor = ForeColor;
            browseBtn.BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248);
            browseBtn.ForeColor = ForeColor;

            Controls.AddRange(new Control[] { lblPath, _pathBox, browseBtn, lblPreset, _presetCombo, _stayAwake, _screenOff, _alwaysOnTop, _noAudio, launchBtn });
        }

        private static string EnsureEmbeddedScrcpy()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream res = asm.GetManifestResourceStream("scrcpy.zip"))
                {
                    if (res == null) return null;
                    string targetDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"ZestADB\scrcpy");
                    string exePath = Path.Combine(targetDir, "scrcpy.exe");
                    if (!File.Exists(exePath))
                    {
                        Directory.CreateDirectory(targetDir);
                        string tmpZip = Path.Combine(Path.GetTempPath(), "zestadb_scrcpy_" + Guid.NewGuid().ToString("N") + ".zip");
                        using (FileStream fs = File.Create(tmpZip))
                        {
                            res.CopyTo(fs);
                        }
                        try
                        {
                            ZipFile.ExtractToDirectory(tmpZip, targetDir);
                        }
                        finally
                        {
                            try { File.Delete(tmpZip); } catch { }
                        }
                    }
                    return exePath;
                }
            }
            catch { return null; }
        }

        public static string FindScrcpyPath()
        {
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scrcpy.exe");
            if (File.Exists(local)) return local;
            string embedded = EnsureEmbeddedScrcpy();
            if (!string.IsNullOrEmpty(embedded) && File.Exists(embedded)) return embedded;
            string[] candidates = new[]
            {
                @"C:\scrcpy\scrcpy.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), @"scrcpy\scrcpy.exe")
            };
            foreach (string c in candidates) if (File.Exists(c)) return c;
            return "scrcpy.exe";
        }

        private void LaunchScrcpy()
        {
            StringBuilder args = new StringBuilder();
            args.Append("-s \"").Append(_serial).Append("\"");
            int p = _presetCombo.SelectedIndex;
            if (p == 1) args.Append(" --max-fps=120 --video-bit-rate=16M");
            else if (p == 2) args.Append(" --max-fps=90 --video-bit-rate=8M");
            else if (p == 3) args.Append(" --no-video");
            else if (p == 4) args.Append(" --max-size=1024 --video-bit-rate=4M --max-fps=60");

            if (_stayAwake.Checked) args.Append(" -w");
            if (_screenOff.Checked) args.Append(" -S");
            if (_alwaysOnTop.Checked) args.Append(" --always-on-top");
            if (_noAudio.Checked && p != 3) args.Append(" --no-audio");

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = _pathBox.Text.Trim(),
                    Arguments = args.ToString(),
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.EnvironmentVariables["ADB"] = AdbClient.ResolveAdbPath();
                Process.Start(psi);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not launch scrcpy:\n" + ex.Message + "\n\nSelect scrcpy.exe using Browse.", "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    public class DeviceInfoRebootForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private Label _summaryLbl;
        private TextBox _searchBox;
        private DoubleBufferedListView _propList;
        private readonly List<string[]> _props = new List<string[]>();

        public DeviceInfoRebootForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Device Info, Props & Reboot — " + serial;
            Size = new Size(820, 580);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Panel top = new Panel { Dock = DockStyle.Top, Height = 104 };
            Button bSys = MakeBtn("Reboot System", 10, 10, 120, dark);
            bSys.Click += async delegate { await DoRebootAsync(""); };
            Button bRec = MakeBtn("Recovery", 136, 10, 95, dark);
            bRec.Click += async delegate { await DoRebootAsync("recovery"); };
            Button bBl = MakeBtn("Bootloader", 237, 10, 100, dark);
            bBl.Click += async delegate { await DoRebootAsync("bootloader"); };
            Button bFb = MakeBtn("Fastbootd", 343, 10, 95, dark);
            bFb.Click += async delegate { await DoRebootAsync("fastboot"); };
            Button bEdl = MakeBtn("EDL", 444, 10, 68, dark);
            bEdl.Click += async delegate { await DoRebootAsync("edl"); };

            _summaryLbl = new Label { Text = "Loading device info...", Location = new Point(10, 44), Width = 780, Height = 24 };
            _searchBox = new TextBox { Location = new Point(10, 72), Width = 340 };
            _searchBox.TextChanged += delegate { RenderProps(); };
            Button refreshBtn = MakeBtn("Refresh", 360, 70, 82, dark);
            refreshBtn.Click += async delegate { await LoadInfoAsync(); };

            top.Controls.AddRange(new Control[] { bSys, bRec, bBl, bFb, bEdl, _summaryLbl, _searchBox, refreshBtn });

            _propList = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = dark ? Color.FromArgb(23, 24, 31) : Color.White,
                ForeColor = ForeColor
            };
            _propList.Columns.Add("Property", 330);
            _propList.Columns.Add("Value", 440);

            if (dark)
            {
                _searchBox.BackColor = Color.FromArgb(39, 42, 54);
                _searchBox.ForeColor = Color.White;
            }

            Controls.Add(_propList);
            Controls.Add(top);
            Shown += async delegate { await LoadInfoAsync(); };
        }

        private static Button MakeBtn(string text, int x, int y, int w, bool dark)
        {
            return new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = dark ? Color.White : Color.FromArgb(27, 28, 32)
            };
        }

        private async Task DoRebootAsync(string target)
        {
            string label = string.IsNullOrEmpty(target) ? "System" : target;
            if (MessageBox.Show("Reboot phone to " + label + "?", "Confirm Reboot", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string arg = string.IsNullOrEmpty(target)
                ? string.Format("-s \"{0}\" reboot", _serial)
                : string.Format("-s \"{0}\" reboot {1}", _serial, target);
            await _adb.RunAsync(arg, null, CancellationToken.None);
            Close();
        }

        private async Task LoadInfoAsync()
        {
            _summaryLbl.Text = "Reading device props & battery...";
            AdbResult propRes = await _adb.RunAsync(string.Format("-s \"{0}\" shell getprop", _serial), null, CancellationToken.None);
            AdbResult selRes = await _adb.RunAsync(string.Format("-s \"{0}\" shell getenforce", _serial), null, CancellationToken.None);
            AdbResult batRes = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"dumpsys battery | grep -E 'level|temperature'\"", _serial), null, CancellationToken.None);

            _props.Clear();
            string model = "", androidVer = "", sdk = "", slot = "";
            foreach (Match m in Regex.Matches(propRes.StdOut ?? "", @"\[([^\]]+)\]:\s*\[([^\]]*)\]"))
            {
                string k = m.Groups[1].Value;
                string v = m.Groups[2].Value;
                _props.Add(new[] { k, v });
                if (k == "ro.product.model") model = v;
                else if (k == "ro.build.version.release") androidVer = v;
                else if (k == "ro.build.version.sdk") sdk = v;
                else if (k == "ro.boot.slot_suffix") slot = v;
            }

            string sel = (selRes.StdOut ?? "").Trim();
            string bat = (batRes.StdOut ?? "").Replace("\r", "").Replace("\n", " | ").Trim(' ', '|');
            _summaryLbl.Text = string.Format("{0} | Android {1} (SDK {2}) | Slot: {3} | SELinux: {4} | {5}",
                model, androidVer, sdk, string.IsNullOrEmpty(slot) ? "non-A/B" : slot, sel, bat);
            RenderProps();
        }

        private void RenderProps()
        {
            string q = (_searchBox.Text ?? "").Trim();
            _propList.BeginUpdate();
            _propList.Items.Clear();
            foreach (string[] p in _props)
            {
                if (!string.IsNullOrEmpty(q) &&
                    p[0].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    p[1].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                ListViewItem item = new ListViewItem(p[0]);
                item.SubItems.Add(p[1]);
                _propList.Items.Add(item);
            }
            _propList.EndUpdate();
        }
    }

    public class ScreenCaptureForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private TextBox _outDirBox;
        private ComboBox _bitrateCombo;
        private Label _statusLbl;
        private Button _recBtn;
        private CheckBox _sysAudioChk;
        private Process _recProc;
        private bool _recording = false;
        private bool _recViaScrcpy = false;
        private string _scrcpyOutPath = "";

        public ScreenCaptureForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Screenshot & Screen Recorder — " + serial;
            Size = new Size(520, 260);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lblOut = new Label { Text = "Save Folder:", Location = new Point(16, 16), AutoSize = true };
            _outDirBox = new TextBox { Location = new Point(16, 40), Width = 384, Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) };
            Button browseBtn = new Button
            {
                Text = "Browse",
                Location = new Point(408, 38),
                Size = new Size(80, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            browseBtn.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog { SelectedPath = _outDirBox.Text })
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK) _outDirBox.Text = fbd.SelectedPath;
                }
            };

            Label lblRate = new Label { Text = "Recording Bitrate:", Location = new Point(16, 80), AutoSize = true };
            _bitrateCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(140, 77), Width = 128 };
            _bitrateCombo.Items.AddRange(new object[] { "8 Mbps", "16 Mbps", "24 Mbps" });
            _bitrateCombo.SelectedIndex = 1;

            _sysAudioChk = new CheckBox { Text = "Include System Audio", Location = new Point(282, 79), AutoSize = true, Checked = true };

            Button shotBtn = new Button
            {
                Text = "Take Screenshot (PNG + Clipboard)",
                Location = new Point(16, 120),
                Size = new Size(236, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            shotBtn.Click += async delegate { await TakeScreenshotAsync(); };

            _recBtn = new Button
            {
                Text = "Start Screen Record",
                Location = new Point(264, 120),
                Size = new Size(224, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 155, 86),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _recBtn.Click += async delegate { await ToggleRecordAsync(); };

            _statusLbl = new Label { Text = "Ready.", Location = new Point(16, 174), Width = 472, Height = 32 };

            if (dark)
            {
                _outDirBox.BackColor = Color.FromArgb(39, 42, 54);
                _outDirBox.ForeColor = Color.White;
                _bitrateCombo.BackColor = Color.FromArgb(39, 42, 54);
                _bitrateCombo.ForeColor = Color.White;
            }

            Controls.AddRange(new Control[] { lblOut, _outDirBox, browseBtn, lblRate, _bitrateCombo, _sysAudioChk, shotBtn, _recBtn, _statusLbl });
            FormClosing += delegate
            {
                try
                {
                    if (_recProc != null && !_recProc.HasExited)
                    {
                        if (_recViaScrcpy && _recProc.CloseMainWindow()) _recProc.WaitForExit(3000);
                        if (!_recProc.HasExited) _recProc.Kill();
                    }
                }
                catch { }
            };
        }

        private async Task TakeScreenshotAsync()
        {
            _statusLbl.Text = "Capturing screenshot...";
            string remoteTmp = "/data/local/tmp/zest_shot.png";
            string outDir = _outDirBox.Text.Trim();
            Directory.CreateDirectory(outDir);
            string outPath = Path.Combine(outDir, "ZestADB_Screen_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");

            AdbResult cap = await _adb.RunAsync(string.Format("-s \"{0}\" shell screencap -p {1}", _serial, remoteTmp), null, CancellationToken.None);
            if (cap.ExitCode != 0)
            {
                _statusLbl.Text = "Screenshot failed: " + (cap.StdErr ?? cap.StdOut ?? "").Trim();
                return;
            }
            AdbResult pull = await _adb.PullAsync(_serial, remoteTmp, outPath, null, CancellationToken.None);
            await _adb.RunAsync(string.Format("-s \"{0}\" shell rm -f {1}", _serial, remoteTmp), null, CancellationToken.None);
            if (pull.ExitCode == 0 && File.Exists(outPath) && new FileInfo(outPath).Length > 0)
            {
                try
                {
                    byte[] pngBytes = File.ReadAllBytes(outPath);
                    using (MemoryStream ms = new MemoryStream(pngBytes))
                    using (Image img = Image.FromStream(ms))
                    {
                        Clipboard.SetImage(new Bitmap(img));
                    }
                }
                catch { }
                _statusLbl.Text = "Saved & copied to clipboard:\n" + outPath;
            }
            else
            {
                _statusLbl.Text = "Screenshot pull failed: " + (pull.StdErr ?? "").Trim();
            }
        }

        private async Task ToggleRecordAsync()
        {
            string remoteTmp = "/data/local/tmp/zest_rec.mp4";
            string outDir = _outDirBox.Text.Trim();
            Directory.CreateDirectory(outDir);

            if (!_recording)
            {
                _recording = true;
                _recBtn.Text = "Stop & Save";
                _recBtn.BackColor = Color.FromArgb(220, 72, 92);
                int rateMbps = _bitrateCombo.SelectedIndex == 0 ? 8 : (_bitrateCombo.SelectedIndex == 2 ? 24 : 16);
                int rateBps = rateMbps * 1000000;

                if (_sysAudioChk.Checked)
                {
                    _recViaScrcpy = true;
                    _scrcpyOutPath = Path.Combine(outDir, "ZestADB_Rec_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
                    _statusLbl.Text = "Recording Video + System Audio... Click Stop & Save when done.";
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = ScrcpyForm.FindScrcpyPath(),
                        Arguments = string.Format("-s \"{0}\" --no-audio-playback --audio-source=playback --audio-dup --audio-codec=aac --video-bit-rate={1}M --window-width=260 --window-height=540 --window-title=\"ZestADB Recorder (Click Stop)\" --record=\"{2}\"", _serial, rateMbps, _scrcpyOutPath),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    psi.EnvironmentVariables["ADB"] = AdbClient.ResolveAdbPath();
                    _recProc = Process.Start(psi);
                }
                else
                {
                    AdbResult suCheck = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c id\"", _serial), null, CancellationToken.None);
                    bool hasRoot = (suCheck.StdOut ?? "").IndexOf("uid=0", StringComparison.Ordinal) >= 0;
                    if (hasRoot)
                    {
                        _recViaScrcpy = false;
                        await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c 'rm -f {1}'\"", _serial, remoteTmp), null, CancellationToken.None);
                        _statusLbl.Text = "Recording video-only (root)... Click Stop & Save when done.";
                        _recProc = Process.Start(new ProcessStartInfo
                        {
                            FileName = _adb.AdbPath,
                            Arguments = string.Format("-s \"{0}\" shell \"su -c 'screenrecord --bit-rate {1} {2}'\"", _serial, rateBps, remoteTmp),
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                    }
                    else
                    {
                        _recViaScrcpy = true;
                        _scrcpyOutPath = Path.Combine(outDir, "ZestADB_Rec_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
                        _statusLbl.Text = "Recording video-only via Scrcpy... Click Stop & Save when done.";
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = ScrcpyForm.FindScrcpyPath(),
                            Arguments = string.Format("-s \"{0}\" --no-audio --video-bit-rate={1}M --window-width=260 --window-height=540 --record=\"{2}\"", _serial, rateMbps, _scrcpyOutPath),
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        psi.EnvironmentVariables["ADB"] = AdbClient.ResolveAdbPath();
                        _recProc = Process.Start(psi);
                    }
                }
            }
            else
            {
                _recording = false;
                _recBtn.Enabled = false;

                if (_recViaScrcpy)
                {
                    _statusLbl.Text = "Finalizing MP4 (Video + Audio)...";
                    try
                    {
                        if (_recProc != null && !_recProc.HasExited)
                        {
                            _recProc.CloseMainWindow();
                            await Task.Run(delegate { try { _recProc.WaitForExit(8000); } catch { } });
                            if (!_recProc.HasExited) _recProc.Kill();
                        }
                    }
                    catch { }
                    _recBtn.Text = "Start Screen Record";
                    _recBtn.BackColor = Color.FromArgb(46, 155, 86);
                    _recBtn.Enabled = true;
                    _statusLbl.Text = (File.Exists(_scrcpyOutPath) && new FileInfo(_scrcpyOutPath).Length > 0)
                        ? "Saved MP4 (with System Audio):\n" + _scrcpyOutPath
                        : "Recording stopped (no file saved).";
                    return;
                }

                _statusLbl.Text = "Finalizing MP4 & pulling...";
                await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c 'pkill -2 screenrecord || killall -2 screenrecord'\"", _serial), null, CancellationToken.None);
                await Task.Run(delegate
                {
                    try { if (_recProc != null && !_recProc.HasExited) _recProc.WaitForExit(5000); } catch { }
                });
                await Task.Delay(500);
                try { if (_recProc != null && !_recProc.HasExited) _recProc.Kill(); } catch { }

                await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c 'chmod 644 {1} 2>/dev/null'\"", _serial, remoteTmp), null, CancellationToken.None);
                string outPath = Path.Combine(outDir, "ZestADB_Rec_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
                AdbResult pull = await _adb.PullAsync(_serial, remoteTmp, outPath, null, CancellationToken.None);
                await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c 'rm -f {1}'\"", _serial, remoteTmp), null, CancellationToken.None);
                _recBtn.Text = "Start Screen Record";
                _recBtn.BackColor = Color.FromArgb(46, 155, 86);
                _recBtn.Enabled = true;
                _statusLbl.Text = (pull.ExitCode == 0 && File.Exists(outPath))
                    ? "Saved recording:\n" + outPath
                    : "Recording pull failed: " + (pull.StdErr ?? "").Trim();
            }
        }
    }

    public class PartitionBackupForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private TextBox _searchBox;
        private TextBox _customPartBox;
        private TextBox _outDirBox;
        private CheckBox _showApexChk;
        private DoubleBufferedListView _partList;
        private Label _statusLbl;
        private readonly List<string[]> _allParts = new List<string[]>();
        private bool _isAlreadyRoot = false;
        private CancellationTokenSource _cts;

        public PartitionBackupForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Root Partition & .img Puller — " + serial;
            Size = new Size(680, 540);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lblTop = new Label { Text = "Search dynamic (/dev/block/mapper) & physical (/dev/block/by-name) partitions:", Location = new Point(14, 12), AutoSize = true };
            _searchBox = new TextBox { Location = new Point(14, 36), Width = 330 };
            _searchBox.TextChanged += delegate { RenderPartitions(); };
            _showApexChk = new CheckBox { Text = "Show APEX", Location = new Point(352, 38), AutoSize = true };
            _showApexChk.CheckedChanged += delegate { RenderPartitions(); };
            Button scanBtn = new Button
            {
                Text = "Scan Partitions",
                Location = new Point(518, 34),
                Size = new Size(132, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            scanBtn.Click += async delegate { await ScanPartitionsAsync(); };

            _partList = new DoubleBufferedListView
            {
                Location = new Point(14, 68),
                Size = new Size(636, 260),
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = dark ? Color.FromArgb(23, 24, 31) : Color.White,
                ForeColor = ForeColor
            };
            _partList.Columns.Add("Partition Name", 280);
            _partList.Columns.Add("Block Path", 330);

            Label lblCustom = new Label { Text = "Or custom partition / block:", Location = new Point(14, 338), AutoSize = true };
            _customPartBox = new TextBox { Location = new Point(196, 335), Width = 314 };
            Button pullCustomBtn = new Button
            {
                Text = "Pull Custom .img",
                Location = new Point(518, 333),
                Size = new Size(132, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            pullCustomBtn.Click += async delegate
            {
                string p = (_customPartBox.Text ?? "").Trim();
                if (!string.IsNullOrEmpty(p))
                {
                    if (!p.StartsWith("/"))
                    {
                        AdbResult r = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c 'if [ -e /dev/block/mapper/{1} ]; then echo /dev/block/mapper/{1}; else echo /dev/block/by-name/{1}; fi'\"", _serial, p), null, CancellationToken.None);
                        string resolved = (r.StdOut ?? "").Trim();
                        if (!string.IsNullOrEmpty(resolved)) p = resolved;
                    }
                    await PullPartitionsAsync(new[] { new[] { Path.GetFileName(p), p } });
                }
            };

            Label lblOut = new Label { Text = "Save .img Folder:", Location = new Point(14, 374), AutoSize = true };
            string defDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ZestADB_Backups");
            _outDirBox = new TextBox { Location = new Point(14, 398), Width = 542, Text = defDir };
            Button browseBtn = new Button
            {
                Text = "Browse",
                Location = new Point(564, 396),
                Size = new Size(86, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            browseBtn.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK) _outDirBox.Text = fbd.SelectedPath;
                }
            };

            Button backupBtn = new Button
            {
                Text = "Pull Checked .img",
                Location = new Point(490, 440),
                Size = new Size(160, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            backupBtn.Click += async delegate
            {
                List<string[]> list = new List<string[]>();
                foreach (ListViewItem it in _partList.CheckedItems) list.Add((string[])it.Tag);
                if (list.Count == 0 && _partList.SelectedItems.Count > 0) list.Add((string[])_partList.SelectedItems[0].Tag);
                if (list.Count > 0) await PullPartitionsAsync(list.ToArray());
            };

            _statusLbl = new Label { Text = "Ready (streams directly via adb exec-out, no /sdcard space needed).", Location = new Point(14, 440), Width = 468, Height = 44 };

            if (dark)
            {
                _searchBox.BackColor = Color.FromArgb(39, 42, 54);
                _searchBox.ForeColor = Color.White;
                _customPartBox.BackColor = Color.FromArgb(39, 42, 54);
                _customPartBox.ForeColor = Color.White;
                _outDirBox.BackColor = Color.FromArgb(39, 42, 54);
                _outDirBox.ForeColor = Color.White;
            }

            Controls.AddRange(new Control[] { lblTop, _searchBox, _showApexChk, scanBtn, _partList, lblCustom, _customPartBox, pullCustomBtn, lblOut, _outDirBox, browseBtn, backupBtn, _statusLbl });
            Shown += async delegate { await ScanPartitionsAsync(); };
            FormClosing += delegate { if (_cts != null) _cts.Cancel(); };
        }

        private async Task ScanPartitionsAsync()
        {
            _statusLbl.Text = "Scanning mapper & by-name partitions...";
            _allParts.Clear();

            AdbResult idRes = await _adb.RunAsync(string.Format("-s \"{0}\" shell id", _serial), null, CancellationToken.None);
            _isAlreadyRoot = (idRes.StdOut ?? "").IndexOf("uid=0", StringComparison.Ordinal) >= 0;

            string mapCmd = _isAlreadyRoot
                ? string.Format("-s \"{0}\" shell \"ls -1 /dev/block/mapper 2>/dev/null\"", _serial)
                : string.Format("-s \"{0}\" shell \"su -c 'ls -1 /dev/block/mapper 2>/dev/null'\"", _serial);
            AdbResult mapRes = await _adb.RunAsync(mapCmd, null, CancellationToken.None);
            foreach (string raw in (mapRes.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                if (string.IsNullOrEmpty(name) || name == "by-uuid") continue;
                _allParts.Add(new[] { name, "/dev/block/mapper/" + name });
            }

            string bnCmd = _isAlreadyRoot
                ? string.Format("-s \"{0}\" shell \"ls -1 /dev/block/by-name 2>/dev/null\"", _serial)
                : string.Format("-s \"{0}\" shell \"su -c 'ls -1 /dev/block/by-name 2>/dev/null'\"", _serial);
            AdbResult bnRes = await _adb.RunAsync(bnCmd, null, CancellationToken.None);
            foreach (string raw in (bnRes.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                if (string.IsNullOrEmpty(name) || name == "by-uuid") continue;
                _allParts.Add(new[] { name, "/dev/block/by-name/" + name });
            }

            if (_allParts.Count == 0)
            {
                foreach (string d in new[] { "system_a", "system_ext_a", "vendor_a", "product_a", "odm_a", "my_product_a", "my_stock_a" })
                    _allParts.Add(new[] { d, "/dev/block/mapper/" + d });
                foreach (string p in new[] { "super", "boot_a", "init_boot_a", "vendor_boot_a", "dtbo_a", "recovery_a", "vbmeta_a" })
                    _allParts.Add(new[] { p, "/dev/block/by-name/" + p });
                _statusLbl.Text = "Root not detected; showing common partition paths.";
            }
            else
            {
                _statusLbl.Text = string.Format("Found {0} partitions ({1}). Check any to pull .img.", _allParts.Count, _isAlreadyRoot ? "recovery/root" : "su");
            }
            RenderPartitions();
        }

        private void RenderPartitions()
        {
            string q = (_searchBox.Text ?? "").Trim();
            bool showApex = _showApexChk.Checked;
            _partList.BeginUpdate();
            _partList.Items.Clear();
            foreach (string[] p in _allParts)
            {
                if (!showApex && p[0].StartsWith("com.android.", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(q) && p[0].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && p[1].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                ListViewItem item = new ListViewItem(p[0]);
                item.SubItems.Add(p[1]);
                item.Tag = p;
                _partList.Items.Add(item);
            }
            _partList.EndUpdate();
        }

        private async Task PullPartitionsAsync(string[][] targets)
        {
            _cts = new CancellationTokenSource();
            string outDir = _outDirBox.Text.Trim();
            Directory.CreateDirectory(outDir);
            int ok = 0;

            try
            {
                foreach (string[] t in targets)
                {
                    string safeName = t[0].Replace(':', '_');
                    string blk = t[1];
                    string localOut = Path.Combine(outDir, safeName + ".img");
                    _statusLbl.Text = "Pulling " + safeName + ".img (streaming)...";

                    long bytes = await StreamPartitionAsync(blk, localOut, _cts.Token);
                    if (bytes > 0) ok++;
                    else if (File.Exists(localOut) && new FileInfo(localOut).Length == 0) File.Delete(localOut);
                }
                _statusLbl.Text = string.Format("Done! Pulled {0}/{1} .img file(s) to:\n{2}", ok, targets.Length, outDir);
            }
            catch (OperationCanceledException)
            {
                _statusLbl.Text = "Partition pull cancelled.";
            }
            catch (Exception ex)
            {
                _statusLbl.Text = "Error: " + ex.Message;
            }
        }

        private Task<long> StreamPartitionAsync(string blockPath, string localOut, CancellationToken token)
        {
            return Task.Run(delegate
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = _adb.AdbPath,
                    Arguments = _isAlreadyRoot
                        ? string.Format("-s \"{0}\" exec-out \"dd if={1} bs=1048576 2>/dev/null\"", _serial, blockPath)
                        : string.Format("-s \"{0}\" exec-out \"su -c 'dd if={1} bs=1048576 2>/dev/null'\"", _serial, blockPath),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };

                long total = 0;
                using (Process proc = Process.Start(psi))
                using (Stream stdout = proc.StandardOutput.BaseStream)
                using (FileStream fs = new FileStream(localOut, FileMode.Create, FileAccess.Write, FileShare.None, 262144))
                {
                    byte[] buf = new byte[262144];
                    int read;
                    DateTime lastUi = DateTime.UtcNow;
                    while ((read = stdout.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (token.IsCancellationRequested)
                        {
                            try { proc.Kill(); } catch { }
                            token.ThrowIfCancellationRequested();
                        }
                        fs.Write(buf, 0, read);
                        total += read;
                        if ((DateTime.UtcNow - lastUi).TotalMilliseconds >= 250)
                        {
                            lastUi = DateTime.UtcNow;
                            long mb = total / (1024 * 1024);
                            try
                            {
                                BeginInvoke((Action)delegate
                                {
                                    if (!IsDisposed) _statusLbl.Text = string.Format("Pulling {0}... {1} MB", Path.GetFileName(localOut), mb);
                                });
                            }
                            catch { }
                        }
                    }
                    proc.WaitForExit();
                }
                return total;
            }, token);
        }
    }

    public class SmartBackupForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private readonly List<CheckBox> _dirChecks = new List<CheckBox>();
        private TextBox _outDirBox;
        private ExpressiveProgressBar _bar;
        private Label _statusLbl;

        public SmartBackupForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Smart Media Backup (Skip Existing) — " + serial;
            Size = new Size(520, 320);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lbl = new Label { Text = "Folders to sync (skips files already backed up):", Location = new Point(16, 14), AutoSize = true };
            string[] dirs = new[] { "/sdcard/DCIM", "/sdcard/Download", "/sdcard/Documents", "/sdcard/Pictures", "/sdcard/Music" };
            for (int i = 0; i < dirs.Length; i++)
            {
                CheckBox ck = new CheckBox
                {
                    Text = dirs[i],
                    Location = new Point(18 + (i % 2) * 220, 42 + (i / 2) * 26),
                    AutoSize = true,
                    Checked = (i < 3)
                };
                _dirChecks.Add(ck);
                Controls.Add(ck);
            }

            Label lblOut = new Label { Text = "PC Backup Folder:", Location = new Point(16, 130), AutoSize = true };
            string defDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ZestADB_Backup");
            _outDirBox = new TextBox { Location = new Point(16, 154), Width = 384, Text = defDir };
            Button browseBtn = new Button
            {
                Text = "Browse",
                Location = new Point(408, 152),
                Size = new Size(80, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            browseBtn.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    if (fbd.ShowDialog(this) == DialogResult.OK) _outDirBox.Text = fbd.SelectedPath;
                }
            };

            _bar = new ExpressiveProgressBar { Location = new Point(16, 194), Size = new Size(472, 12) };
            _statusLbl = new Label { Text = "Ready.", Location = new Point(16, 214), Width = 310, Height = 44 };

            Button syncBtn = new Button
            {
                Text = "Start Smart Sync",
                Location = new Point(338, 220),
                Size = new Size(150, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 155, 86),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            syncBtn.Click += async delegate { await RunSyncAsync(syncBtn); };

            if (dark)
            {
                _outDirBox.BackColor = Color.FromArgb(39, 42, 54);
                _outDirBox.ForeColor = Color.White;
            }

            Controls.AddRange(new Control[] { lbl, lblOut, _outDirBox, browseBtn, _bar, _statusLbl, syncBtn });
        }

        private async Task RunSyncAsync(Button btn)
        {
            btn.Enabled = false;
            int copied = 0, skipped = 0;
            try
            {
                string rootOut = _outDirBox.Text.Trim();
                List<string[]> files = new List<string[]>();
                _statusLbl.Text = "Scanning phone folders...";

                foreach (CheckBox ck in _dirChecks)
                {
                    if (!ck.Checked) continue;
                    string rDir = ck.Text;
                    AdbResult res = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"find '{1}' -type f -exec stat -c '%s|%n' {{}} + 2>/dev/null\"", _serial, rDir), null, CancellationToken.None);
                    foreach (string raw in (res.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int sep = raw.IndexOf('|');
                        if (sep > 0) files.Add(new[] { raw.Substring(0, sep).Trim(), raw.Substring(sep + 1).Trim() });
                    }
                }

                for (int i = 0; i < files.Count; i++)
                {
                    long rSize = 0;
                    long.TryParse(files[i][0], out rSize);
                    string rPath = files[i][1];
                    string rel = rPath.Replace("/sdcard/", "").TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                    string dest = Path.Combine(rootOut, rel);

                    if (File.Exists(dest) && new FileInfo(dest).Length == rSize)
                    {
                        skipped++;
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        _statusLbl.Text = string.Format("Copying ({0}/{1}): {2}", i + 1, files.Count, Path.GetFileName(dest));
                        await _adb.PullAsync(_serial, rPath, dest, null, CancellationToken.None);
                        copied++;
                    }
                    _bar.Value = (i + 1) * 100 / Math.Max(1, files.Count);
                }
                _statusLbl.Text = string.Format("Sync complete! Copied: {0}, Skipped existing: {1}", copied, skipped);
            }
            finally
            {
                btn.Enabled = true;
            }
        }
    }

    public class QuickSendTextForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private TextBox _inputBox;
        private Label _statusLbl;

        public QuickSendTextForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Open URL / Send Text to Phone — " + serial;
            Size = new Size(480, 210);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lbl = new Label { Text = "Enter URL (https://...) or text to type on phone:", Location = new Point(16, 16), AutoSize = true };
            _inputBox = new TextBox { Location = new Point(16, 42), Width = 432 };

            Button urlBtn = new Button
            {
                Text = "Open URL on Phone",
                Location = new Point(16, 82),
                Size = new Size(206, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            urlBtn.Click += async delegate { await OpenUrlAsync(); };

            Button txtBtn = new Button
            {
                Text = "Type Text on Phone",
                Location = new Point(242, 82),
                Size = new Size(206, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 155, 86),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            txtBtn.Click += async delegate { await SendTextAsync(); };

            _statusLbl = new Label { Text = "Ready.", Location = new Point(16, 128), Width = 432, Height = 28 };

            if (dark)
            {
                _inputBox.BackColor = Color.FromArgb(39, 42, 54);
                _inputBox.ForeColor = Color.White;
            }

            Controls.AddRange(new Control[] { lbl, _inputBox, urlBtn, txtBtn, _statusLbl });
        }

        private async Task OpenUrlAsync()
        {
            string url = (_inputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(url)) return;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;
            await _adb.RunAsync(string.Format("-s \"{0}\" shell am start -a android.intent.action.VIEW -d \"{1}\"", _serial, url), null, CancellationToken.None);
            _statusLbl.Text = "Opened URL on phone.";
        }

        private async Task SendTextAsync()
        {
            string txt = _inputBox.Text ?? "";
            if (string.IsNullOrEmpty(txt)) return;
            string escaped = txt.Replace(" ", "%s").Replace("\"", "\\\"");
            await _adb.RunAsync(string.Format("-s \"{0}\" shell input text \"{1}\"", _serial, escaped), null, CancellationToken.None);
            _statusLbl.Text = "Sent text to phone.";
        }
    }

    public class SplitApkInstallerForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private TextBox _pathBox;
        private CheckBox _allowDowngradeChk;
        private CheckBox _grantPermsChk;
        private TextBox _logBox;
        private Button _installBtn;
        private Label _statusLbl;
        private string[] _selectedFiles = new string[0];

        public SplitApkInstallerForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Split APK / .apks / .xapk Installer — " + serial;
            Size = new Size(620, 410);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lbl = new Label { Text = "Select a bundle (.apks / .xapk / .apkm) or multiple .apk files:", Location = new Point(16, 14), AutoSize = true };
            _pathBox = new TextBox { Location = new Point(16, 38), Width = 472, ReadOnly = true };
            Button browseBtn = new Button
            {
                Text = "Browse",
                Location = new Point(496, 36),
                Size = new Size(92, 26),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            browseBtn.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "Select Split APK Bundle or APKs";
                    ofd.Filter = "APK Bundles & Files|*.apks;*.xapk;*.apkm;*.apk|All Files|*.*";
                    ofd.Multiselect = true;
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        _selectedFiles = ofd.FileNames;
                        _pathBox.Text = _selectedFiles.Length == 1
                            ? _selectedFiles[0]
                            : string.Format("{0} files selected ({1})", _selectedFiles.Length, Path.GetFileName(_selectedFiles[0]) + ", ...");
                    }
                }
            };

            _allowDowngradeChk = new CheckBox { Text = "Allow downgrade (-d)", Location = new Point(16, 74), AutoSize = true };
            _grantPermsChk = new CheckBox { Text = "Grant runtime permissions (-g)", Location = new Point(186, 74), AutoSize = true, Checked = true };

            _installBtn = new Button
            {
                Text = "Install Bundle",
                Location = new Point(448, 68),
                Size = new Size(140, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _installBtn.Click += async delegate { await InstallAsync(); };

            _logBox = new TextBox
            {
                Location = new Point(16, 112),
                Size = new Size(572, 214),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BackColor = dark ? Color.FromArgb(14, 15, 20) : Color.FromArgb(248, 250, 253),
                ForeColor = dark ? Color.FromArgb(220, 224, 232) : Color.FromArgb(28, 32, 40),
                BorderStyle = BorderStyle.FixedSingle
            };

            _statusLbl = new Label { Text = "Ready.", Location = new Point(16, 336), Width = 572, Height = 26 };

            if (dark)
            {
                _pathBox.BackColor = Color.FromArgb(39, 42, 54);
                _pathBox.ForeColor = Color.White;
            }

            Controls.AddRange(new Control[] { lbl, _pathBox, browseBtn, _allowDowngradeChk, _grantPermsChk, _installBtn, _logBox, _statusLbl });
        }

        private void AppendLog(string msg)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)delegate { AppendLog(msg); }); } catch { }
                return;
            }
            _logBox.AppendText(msg + Environment.NewLine);
        }

        private async Task InstallAsync()
        {
            if (_selectedFiles == null || _selectedFiles.Length == 0)
            {
                _statusLbl.Text = "Please select a file first.";
                return;
            }

            _installBtn.Enabled = false;
            _logBox.Clear();
            string tmpDir = null;

            try
            {
                List<string> apks = new List<string>();
                List<string> obbs = new List<string>();

                if (_selectedFiles.Length == 1)
                {
                    string ext = Path.GetExtension(_selectedFiles[0]).ToLowerInvariant();
                    if (ext == ".apks" || ext == ".xapk" || ext == ".apkm")
                    {
                        tmpDir = Path.Combine(Path.GetTempPath(), "zestadb_split_" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(tmpDir);
                        _statusLbl.Text = "Extracting bundle...";
                        AppendLog("Extracting: " + Path.GetFileName(_selectedFiles[0]));
                        string srcBundle = _selectedFiles[0];
                        string extractTo = tmpDir;
                        await Task.Run(delegate { ZipFile.ExtractToDirectory(srcBundle, extractTo); });

                        foreach (string f in Directory.GetFiles(tmpDir, "*.apk", SearchOption.AllDirectories))
                            apks.Add(f);
                        foreach (string f in Directory.GetFiles(tmpDir, "*.obb", SearchOption.AllDirectories))
                            obbs.Add(f);
                    }
                    else
                    {
                        apks.Add(_selectedFiles[0]);
                    }
                }
                else
                {
                    foreach (string f in _selectedFiles)
                    {
                        if (string.Equals(Path.GetExtension(f), ".apk", StringComparison.OrdinalIgnoreCase))
                            apks.Add(f);
                    }
                }

                if (apks.Count == 0)
                {
                    _statusLbl.Text = "No .apk files found inside selection.";
                    return;
                }

                AppendLog(string.Format("Found {0} APK file(s).", apks.Count));
                StringBuilder flags = new StringBuilder("-r");
                if (_allowDowngradeChk.Checked) flags.Append(" -d");
                if (_grantPermsChk.Checked) flags.Append(" -g");

                StringBuilder args = new StringBuilder();
                if (apks.Count == 1)
                {
                    args.AppendFormat("-s \"{0}\" install {1} \"{2}\"", _serial, flags.ToString(), apks[0]);
                }
                else
                {
                    args.AppendFormat("-s \"{0}\" install-multiple {1}", _serial, flags.ToString());
                    foreach (string apk in apks)
                        args.AppendFormat(" \"{0}\"", apk);
                }

                _statusLbl.Text = string.Format("Installing {0} APK(s)...", apks.Count);
                AdbResult res = await _adb.RunAsync(args.ToString(), AppendLog, CancellationToken.None);

                if (res.ExitCode == 0 && obbs.Count > 0 && tmpDir != null)
                {
                    foreach (string obb in obbs)
                    {
                        string pkgDir = Path.GetFileName(Path.GetDirectoryName(obb));
                        if (!string.IsNullOrEmpty(pkgDir) && pkgDir.Contains("."))
                        {
                            string remoteObbDir = "/sdcard/Android/obb/" + pkgDir;
                            AppendLog("Pushing OBB -> " + remoteObbDir);
                            await _adb.CreateDirectoryAsync(_serial, remoteObbDir, CancellationToken.None);
                            await _adb.PushAsync(_serial, obb, remoteObbDir, AppendLog, CancellationToken.None);
                        }
                    }
                }

                _statusLbl.Text = res.ExitCode == 0
                    ? "Installed successfully!"
                    : "Install failed (exit " + res.ExitCode + "). See log.";
            }
            catch (Exception ex)
            {
                AppendLog("Error: " + ex.Message);
                _statusLbl.Text = "Error: " + ex.Message;
            }
            finally
            {
                if (!string.IsNullOrEmpty(tmpDir))
                {
                    try { Directory.Delete(tmpDir, true); } catch { }
                }
                _installBtn.Enabled = true;
            }
        }
    }

    public class ModuleManagerForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private DoubleBufferedListView _list;
        private Label _mgrLbl;
        private Label _statusLbl;
        private string _rootTool = "";
        private bool _isAlreadyRoot = false;
        private int _loadGen = 0;

        public ModuleManagerForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Magisk / KernelSU Module Manager — " + serial;
            Size = new Size(820, 520);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Panel top = new Panel { Dock = DockStyle.Top, Height = 44 };
            _mgrLbl = new Label { Text = "Detecting root manager...", Location = new Point(12, 12), Width = 620, Height = 22, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Button refreshBtn = MakeBtn("Refresh", 648, 8, 74, dark);
            refreshBtn.Click += async delegate { await LoadModulesAsync(); };
            Button rebootBtn = MakeBtn("Reboot", 728, 8, 74, dark);
            rebootBtn.Click += async delegate
            {
                if (MessageBox.Show("Reboot device to apply module changes?", "Confirm Reboot", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    await _adb.RunAsync(string.Format("-s \"{0}\" reboot", _serial), null, CancellationToken.None);
                    Close();
                }
            };
            top.Controls.AddRange(new Control[] { _mgrLbl, refreshBtn, rebootBtn });

            _list = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.None,
                BackColor = dark ? Color.FromArgb(23, 24, 31) : Color.White,
                ForeColor = ForeColor
            };
            _list.Columns.Add("Module Name", 230);
            _list.Columns.Add("ID", 170);
            _list.Columns.Add("Version", 100);
            _list.Columns.Add("Author", 130);
            _list.Columns.Add("State", 140);

            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 72 };
            Button enableBtn = MakeBtn("Enable", 12, 10, 86, dark);
            enableBtn.Click += async delegate { await ModifyCheckedAsync("enable"); };

            Button disableBtn = MakeBtn("Disable", 104, 10, 86, dark);
            disableBtn.Click += async delegate { await ModifyCheckedAsync("disable"); };

            Button removeBtn = MakeBtn("Mark Remove", 196, 10, 112, dark);
            removeBtn.Click += async delegate { await ModifyCheckedAsync("remove"); };

            Button unremoveBtn = MakeBtn("Undo Remove", 314, 10, 112, dark);
            unremoveBtn.Click += async delegate { await ModifyCheckedAsync("unremove"); };

            Button flashBtn = new Button
            {
                Text = "Flash Module (.zip)",
                Location = new Point(628, 8),
                Size = new Size(168, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            flashBtn.Click += async delegate { await FlashModuleZipAsync(flashBtn); };

            _statusLbl = new Label { Text = "Changes take effect after reboot.", Location = new Point(12, 46), Width = 780, Height = 20 };
            bottom.Controls.AddRange(new Control[] { enableBtn, disableBtn, removeBtn, unremoveBtn, flashBtn, _statusLbl });

            Controls.Add(_list);
            Controls.Add(bottom);
            Controls.Add(top);
            Shown += async delegate { await LoadModulesAsync(); };
        }

        private static Button MakeBtn(string text, int x, int y, int w, bool dark)
        {
            return new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = dark ? Color.White : Color.FromArgb(27, 28, 32)
            };
        }

        private async Task LoadModulesAsync()
        {
            int gen = ++_loadGen;
            _statusLbl.Text = "Loading modules...";

            AdbResult idRes = await _adb.RunAsync(string.Format("-s \"{0}\" shell id", _serial), null, CancellationToken.None);
            if (gen != _loadGen || IsDisposed) return;
            _isAlreadyRoot = (idRes.StdOut ?? "").IndexOf("uid=0", StringComparison.Ordinal) >= 0;

            if (!_isAlreadyRoot)
            {
                AdbResult suCheck = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c id\"", _serial), null, CancellationToken.None);
                if (gen != _loadGen || IsDisposed) return;
                if ((suCheck.StdOut ?? "").IndexOf("uid=0", StringComparison.Ordinal) < 0)
                {
                    _mgrLbl.Text = "Root (su) not available.";
                    _statusLbl.Text = "Grant root access to shell first.";
                    _list.Items.Clear();
                    return;
                }
            }

            string toolScript = _isAlreadyRoot
                ? string.Format("-s \"{0}\" shell \"if command -v ksud >/dev/null 2>&1; then echo ksud; elif command -v apd >/dev/null 2>&1; then echo apd; elif command -v magisk >/dev/null 2>&1; then echo magisk; else echo recovery; fi\"", _serial)
                : string.Format("-s \"{0}\" shell \"su -c 'if command -v ksud >/dev/null 2>&1; then echo ksud; elif command -v apd >/dev/null 2>&1; then echo apd; elif command -v magisk >/dev/null 2>&1; then echo magisk; else echo unknown; fi'\"", _serial);
            AdbResult toolCheck = await _adb.RunAsync(toolScript, null, CancellationToken.None);
            if (gen != _loadGen || IsDisposed) return;
            _rootTool = (toolCheck.StdOut ?? "").Trim();
            _mgrLbl.Text = "Root Manager: " + (string.IsNullOrEmpty(_rootTool) ? "unknown" : _rootTool) + (_isAlreadyRoot ? " (direct root)" : "");

            string lsCmd = _isAlreadyRoot
                ? string.Format("-s \"{0}\" shell \"ls -1 /data/adb/modules 2>/dev/null\"", _serial)
                : string.Format("-s \"{0}\" shell \"su -c 'ls -1 /data/adb/modules 2>/dev/null'\"", _serial);
            AdbResult idsRes = await _adb.RunAsync(lsCmd, null, CancellationToken.None);
            if (gen != _loadGen || IsDisposed) return;
            List<string> modIds = new List<string>();
            foreach (string raw in (idsRes.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string mId = raw.Trim();
                if (!string.IsNullOrEmpty(mId)) modIds.Add(mId);
            }

            Dictionary<string, Dictionary<string, string>> propsById = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> disabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> removedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (modIds.Count > 0)
            {
                string propCmd = _isAlreadyRoot
                    ? string.Format("-s \"{0}\" shell \"head -n 30 /data/adb/modules/*/module.prop 2>/dev/null; echo ===DIS===; ls -1 /data/adb/modules/*/disable 2>/dev/null; echo ===REM===; ls -1 /data/adb/modules/*/remove 2>/dev/null\"", _serial)
                    : string.Format("-s \"{0}\" shell \"su -c 'head -n 30 /data/adb/modules/*/module.prop 2>/dev/null; echo ===DIS===; ls -1 /data/adb/modules/*/disable 2>/dev/null; echo ===REM===; ls -1 /data/adb/modules/*/remove 2>/dev/null'\"", _serial);
                AdbResult propRes = await _adb.RunAsync(propCmd, null, CancellationToken.None);
                if (gen != _loadGen || IsDisposed) return;

                string mode = "prop";
                string curId = "";
                foreach (string raw in (propRes.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    if (line == "===DIS===") { mode = "dis"; continue; }
                    if (line == "===REM===") { mode = "rem"; continue; }

                    if (mode == "prop")
                    {
                        if (line.StartsWith("==>") && line.EndsWith("<=="))
                        {
                            Match hm = Regex.Match(line, @"/data/adb/modules/([^/]+)/module\.prop");
                            curId = hm.Success ? hm.Groups[1].Value : "";
                            if (!string.IsNullOrEmpty(curId) && !propsById.ContainsKey(curId))
                                propsById[curId] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        }
                        else if (!string.IsNullOrEmpty(curId))
                        {
                            int eq = line.IndexOf('=');
                            if (eq > 0)
                            {
                                string k = line.Substring(0, eq).Trim();
                                string v = line.Substring(eq + 1).Trim();
                                propsById[curId][k] = v;
                            }
                        }
                    }
                    else if (mode == "dis")
                    {
                        Match dm = Regex.Match(line, @"/data/adb/modules/([^/]+)/disable");
                        if (dm.Success) disabledSet.Add(dm.Groups[1].Value);
                    }
                    else if (mode == "rem")
                    {
                        Match rm = Regex.Match(line, @"/data/adb/modules/([^/]+)/remove");
                        if (rm.Success) removedSet.Add(rm.Groups[1].Value);
                    }
                }
            }

            _list.BeginUpdate();
            _list.Items.Clear();
            int count = 0;
            foreach (string id in modIds)
            {
                Dictionary<string, string> p = propsById.ContainsKey(id) ? propsById[id] : null;
                string name = (p != null && p.ContainsKey("name") && !string.IsNullOrEmpty(p["name"])) ? p["name"] : id;
                string ver = (p != null && p.ContainsKey("version")) ? p["version"] : "";
                string auth = (p != null && p.ContainsKey("author")) ? p["author"] : "";
                string state = removedSet.Contains(id) ? "Remove on Reboot" : (disabledSet.Contains(id) ? "Disabled" : "Enabled");

                ListViewItem item = new ListViewItem(name);
                item.SubItems.Add(id);
                item.SubItems.Add(ver);
                item.SubItems.Add(auth);
                item.SubItems.Add(state);
                item.Tag = id;
                _list.Items.Add(item);
                count++;
            }
            _list.EndUpdate();
            _statusLbl.Text = string.Format("Found {0} module(s). Changes take effect after reboot.", count);
        }

        private async Task ModifyCheckedAsync(string action)
        {
            List<string> ids = new List<string>();
            foreach (ListViewItem it in _list.CheckedItems) ids.Add((string)it.Tag);
            if (ids.Count == 0 && _list.SelectedItems.Count > 0) ids.Add((string)_list.SelectedItems[0].Tag);
            if (ids.Count == 0) return;

            foreach (string id in ids)
            {
                string dir = "/data/adb/modules/" + id;
                string cmd = "";
                if (action == "disable") cmd = "touch " + dir + "/disable";
                else if (action == "enable") cmd = "rm -f " + dir + "/disable";
                else if (action == "remove") cmd = "touch " + dir + "/remove";
                else if (action == "unremove") cmd = "rm -f " + dir + "/remove";
                string execCmd = _isAlreadyRoot
                    ? string.Format("-s \"{0}\" shell \"{1}\"", _serial, cmd)
                    : string.Format("-s \"{0}\" shell \"su -c '{1}'\"", _serial, cmd);
                await _adb.RunAsync(execCmd, null, CancellationToken.None);
            }
            await LoadModulesAsync();
        }

        private async Task FlashModuleZipAsync(Button btn)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Select Magisk / KernelSU Module ZIP";
                ofd.Filter = "ZIP Modules (*.zip)|*.zip|All Files|*.*";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                btn.Enabled = false;
                string remoteTmp = "/data/local/tmp/zest_mod.zip";
                try
                {
                    _statusLbl.Text = "Pushing " + Path.GetFileName(ofd.FileName) + "...";
                    AdbResult push = await _adb.PushAsync(_serial, ofd.FileName, remoteTmp, null, CancellationToken.None);
                    if (push.ExitCode != 0)
                    {
                        _statusLbl.Text = "Push failed: " + (push.StdErr ?? "").Trim();
                        return;
                    }

                    string installCmd;
                    if (_rootTool == "ksud") installCmd = "ksud module install " + remoteTmp;
                    else if (_rootTool == "apd") installCmd = "apd module install " + remoteTmp;
                    else if (_rootTool == "magisk") installCmd = "magisk --install-module " + remoteTmp;
                    else
                    {
                        MessageBox.Show("Could not find ksud, apd, or magisk binary on device.", "ZestADB", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    _statusLbl.Text = "Installing module via " + _rootTool + "...";
                    AdbResult res = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"su -c '{1}'\"", _serial, installCmd), null, CancellationToken.None);
                    await _adb.RunAsync(string.Format("-s \"{0}\" shell rm -f {1}", _serial, remoteTmp), null, CancellationToken.None);

                    string output = ((res.StdOut ?? "") + "\n" + (res.StdErr ?? "")).Trim();
                    MessageBox.Show(output.Length > 1500 ? output.Substring(output.Length - 1500) : output,
                        res.ExitCode == 0 ? "Module Installed — Reboot to Apply" : "Module Install Output",
                        MessageBoxButtons.OK,
                        res.ExitCode == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    await LoadModulesAsync();
                }
                finally
                {
                    btn.Enabled = true;
                }
            }
        }
    }

    public class BatteryMonitorForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private readonly System.Windows.Forms.Timer _timer;
        private bool _busy = false;
        private string _lastSummary = "";

        private Label _levelLbl;
        private ExpressiveProgressBar _levelBar;
        private Label _detailsLbl;
        private Label _statusLbl;

        public BatteryMonitorForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Battery & Charging Monitor — " + serial;
            Size = new Size(480, 360);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            _levelLbl = new Label { Text = "Battery: --%", Location = new Point(18, 16), AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold) };
            _levelBar = new ExpressiveProgressBar
            {
                Location = new Point(18, 54),
                Size = new Size(428, 16),
                TrackColor = dark ? Color.FromArgb(44, 48, 60) : Color.FromArgb(220, 227, 238),
                FillColor = Color.FromArgb(46, 155, 86)
            };

            _detailsLbl = new Label
            {
                Text = "Reading battery metrics...",
                Location = new Point(18, 84),
                Size = new Size(428, 178),
                Font = new Font("Consolas", 10f)
            };

            Button refreshBtn = new Button
            {
                Text = "Refresh",
                Location = new Point(18, 272),
                Size = new Size(96, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            refreshBtn.Click += async delegate { await PollAsync(); };

            Button copyBtn = new Button
            {
                Text = "Copy Stats",
                Location = new Point(122, 272),
                Size = new Size(106, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            copyBtn.Click += delegate
            {
                if (!string.IsNullOrEmpty(_lastSummary))
                {
                    Clipboard.SetText(_lastSummary);
                    _statusLbl.Text = "Copied to clipboard!";
                }
            };

            _statusLbl = new Label { Text = "Auto-updates every 2s.", Location = new Point(240, 279), Width = 206, Height = 22 };

            Controls.AddRange(new Control[] { _levelLbl, _levelBar, _detailsLbl, refreshBtn, copyBtn, _statusLbl });

            _timer = new System.Windows.Forms.Timer { Interval = 2000 };
            _timer.Tick += async delegate { await PollAsync(); };
            Shown += async delegate { await PollAsync(); _timer.Start(); };
            FormClosing += delegate { _timer.Stop(); _timer.Dispose(); };
        }

        private async Task PollAsync()
        {
            if (_busy || IsDisposed) return;
            _busy = true;
            try
            {
                string cmd = "dumpsys battery; echo \"---SYS---\"; echo \"curr=$(cat /sys/class/power_supply/battery/current_now 2>/dev/null)\"; echo \"volt=$(cat /sys/class/power_supply/battery/voltage_now 2>/dev/null)\"; echo \"cyc=$(cat /sys/class/power_supply/battery/cycle_count 2>/dev/null)\"; echo \"full=$(cat /sys/class/power_supply/battery/charge_full 2>/dev/null)\"; echo \"design=$(cat /sys/class/power_supply/battery/charge_full_design 2>/dev/null)\"";
                AdbResult res = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"{1}\"", _serial, cmd.Replace("\"", "\\\"")), null, CancellationToken.None);
                if (IsDisposed) return;

                string txt = res.StdOut ?? "";
                int level = ParseInt(txt, @"level:\s*(\d+)");
                int statusCode = ParseInt(txt, @"status:\s*(\d+)");
                int healthCode = ParseInt(txt, @"health:\s*(\d+)");
                int tempRaw = ParseInt(txt, @"temperature:\s*(-?\d+)");
                int voltMv = ParseInt(txt, @"voltage:\s*(\d+)");
                string tech = ParseStr(txt, @"technology:\s*(\S+)");
                bool ac = txt.IndexOf("AC powered: true", StringComparison.OrdinalIgnoreCase) >= 0;
                bool usb = txt.IndexOf("USB powered: true", StringComparison.OrdinalIgnoreCase) >= 0;
                bool wl = txt.IndexOf("Wireless powered: true", StringComparison.OrdinalIgnoreCase) >= 0;

                string currStr = ParseStr(txt, @"curr=(-?\d+)");
                string cycStr = ParseStr(txt, @"cyc=(\d+)");
                string fullStr = ParseStr(txt, @"full=(\d+)");
                string designStr = ParseStr(txt, @"design=(\d+)");

                long currMa = 0;
                if (long.TryParse(currStr, out currMa) && Math.Abs(currMa) > 10000) currMa /= 1000;

                string statusText = statusCode == 2 ? "Charging" : (statusCode == 3 ? "Discharging" : (statusCode == 4 ? "Not Charging" : (statusCode == 5 ? "Full" : "Unknown")));
                string healthText = healthCode == 2 ? "Good" : (healthCode == 3 ? "Overheat" : (healthCode == 4 ? "Dead" : (healthCode == 5 ? "Over Voltage" : (healthCode == 7 ? "Cold" : "Unknown"))));
                string plugged = ac ? "AC Charger" : (usb ? "USB" : (wl ? "Wireless" : "Battery"));

                _levelLbl.Text = string.Format("Battery: {0}%  ({1})", level, statusText);
                _levelBar.Value = Math.Max(0, Math.Min(100, level));
                _levelBar.FillColor = level <= 20 ? Color.FromArgb(228, 86, 102) : (statusCode == 2 ? Color.FromArgb(76, 141, 246) : Color.FromArgb(46, 155, 86));

                StringBuilder sb = new StringBuilder();
                sb.AppendLine(string.Format("Status       : {0} ({1})", statusText, plugged));
                sb.AppendLine(string.Format("Health       : {0}", healthText));
                sb.AppendLine(string.Format("Temperature  : {0:F1} °C", tempRaw / 10.0));
                sb.AppendLine(string.Format("Voltage      : {0:F2} V ({1} mV)", voltMv / 1000.0, voltMv));
                if (!string.IsNullOrEmpty(currStr))
                    sb.AppendLine(string.Format("Current      : {0} mA", currMa));
                if (!string.IsNullOrEmpty(cycStr))
                    sb.AppendLine(string.Format("Cycle Count  : {0}", cycStr));
                if (!string.IsNullOrEmpty(fullStr) || !string.IsNullOrEmpty(designStr))
                {
                    long full = 0, design = 0;
                    long.TryParse(fullStr, out full);
                    long.TryParse(designStr, out design);
                    if (full > 10000) full /= 1000;
                    if (design > 10000) design /= 1000;
                    sb.AppendLine(string.Format("Capacity     : {0} / {1} mAh", full, design));
                }
                if (!string.IsNullOrEmpty(tech))
                    sb.AppendLine(string.Format("Technology   : {0}", tech));

                _lastSummary = sb.ToString();
                _detailsLbl.Text = _lastSummary;
            }
            finally
            {
                _busy = false;
            }
        }

        private static int ParseInt(string text, string pattern)
        {
            Match m = Regex.Match(text, pattern);
            int val = 0;
            if (m.Success) int.TryParse(m.Groups[1].Value, out val);
            return val;
        }

        private static string ParseStr(string text, string pattern)
        {
            Match m = Regex.Match(text, pattern);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
    }

    public class RecoveryMirrorForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private PictureBox _screenBox;
        private Label _statusLbl;
        private CancellationTokenSource _cts;
        private int _devW = 1080;
        private int _devH = 2400;
        private int _bpp = 32;
        private int _stride = 0;
        private bool _useScreencap = false;
        private Point _downPt = Point.Empty;
        private bool _dragging = false;

        public RecoveryMirrorForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "Recovery Screen Mirror (Framebuffer) — " + serial;
            Size = new Size(430, 820);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            _screenBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Black,
                Cursor = Cursors.Hand
            };
            _screenBox.MouseDown += OnScreenMouseDown;
            _screenBox.MouseUp += OnScreenMouseUp;

            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 70 };
            Button bVolUp = MakeKeyBtn("Vol+", 10, 8, 66, 24, dark);
            Button bVolDn = MakeKeyBtn("Vol-", 82, 8, 66, 25, dark);
            Button bPower = MakeKeyBtn("Power", 154, 8, 72, 26, dark);
            Button bSave = new Button
            {
                Text = "Save PNG",
                Location = new Point(232, 8),
                Size = new Size(86, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            bSave.Click += delegate
            {
                if (_screenBox.Image == null) return;
                string outPng = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "ZestADB_Recovery_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                try { _screenBox.Image.Save(outPng, System.Drawing.Imaging.ImageFormat.Png); _statusLbl.Text = "Saved: " + outPng; }
                catch (Exception ex) { _statusLbl.Text = "Save failed: " + ex.Message; }
            };
            Button bSnap = new Button
            {
                Text = "Refresh",
                Location = new Point(324, 8),
                Size = new Size(78, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White
            };
            bSnap.Click += async delegate { await CaptureOnceAsync(); };

            _statusLbl = new Label { Text = "Probing recovery display...", Location = new Point(10, 42), Width = 395, Height = 22 };
            bottom.Controls.AddRange(new Control[] { bVolUp, bVolDn, bPower, bSave, bSnap, _statusLbl });

            Controls.Add(_screenBox);
            Controls.Add(bottom);

            Shown += async delegate { await StartMirrorAsync(); };
            FormClosing += delegate { if (_cts != null) _cts.Cancel(); };
        }

        private Button MakeKeyBtn(string text, int x, int y, int w, int keyCode, bool dark)
        {
            Button b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = ForeColor
            };
            b.Click += async delegate
            {
                await _adb.RunAsync(string.Format("-s \"{0}\" shell input keyevent {1}", _serial, keyCode), null, CancellationToken.None);
            };
            return b;
        }

        private async Task StartMirrorAsync()
        {
            _cts = new CancellationTokenSource();

            AdbResult scProbe = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"command -v screencap\"", _serial), null, _cts.Token);
            if (!string.IsNullOrWhiteSpace(scProbe.StdOut))
            {
                _useScreencap = true;
                _statusLbl.Text = "Live via recovery screencap (click/drag to touch).";
            }
            else
            {
                AdbResult fbInfo = await _adb.RunAsync(
                    string.Format("-s \"{0}\" shell \"if [ -e /dev/graphics/fb0 ]; then echo OK; cat /sys/class/graphics/fb0/virtual_size 2>/dev/null; cat /sys/class/graphics/fb0/bits_per_pixel 2>/dev/null; cat /sys/class/graphics/fb0/stride 2>/dev/null; fi\"", _serial),
                    null, _cts.Token);
                string[] lines = (fbInfo.StdOut ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || lines[0].Trim() != "OK")
                {
                    _statusLbl.Text = "DRM-only recovery: no fb0 or screencap available.";
                    Bitmap notice = new Bitmap(420, 260);
                    using (Graphics g = Graphics.FromImage(notice))
                    {
                        g.Clear(Color.FromArgb(20, 22, 30));
                        using (Font f = new Font("Segoe UI", 10.5f))
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(220, 226, 238)))
                        {
                            StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                            g.DrawString(
                                "Screen mirroring is not supported\nby this recovery kernel.\n\nNo /dev/graphics/fb0 or screencap\nfound (DRM-only: /dev/dri/card0).",
                                f, br, new RectangleF(16, 16, 388, 228), sf);
                        }
                    }
                    _screenBox.Image = notice;
                    return;
                }
                if (lines.Length >= 2)
                {
                    string[] wh = lines[1].Split(',');
                    if (wh.Length == 2)
                    {
                        int.TryParse(wh[0], out _devW);
                        int.TryParse(wh[1], out _devH);
                    }
                }
                if (lines.Length >= 3) int.TryParse(lines[2], out _bpp);
                if (lines.Length >= 4) int.TryParse(lines[3], out _stride);
                if (_stride <= 0) _stride = _devW * Math.Max(2, _bpp / 8);
                _statusLbl.Text = string.Format("Live fb0: {0}x{1} {2}bpp (click/drag to touch).", _devW, _devH, _bpp);
            }

            try
            {
                while (!_cts.IsCancellationRequested && !IsDisposed)
                {
                    await CaptureOnceAsync();
                    await Task.Delay(350, _cts.Token);
                }
            }
            catch (OperationCanceledException) { }
        }

        private async Task CaptureOnceAsync()
        {
            Bitmap bmp = await Task.Run(delegate
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = _adb.AdbPath,
                        Arguments = _useScreencap
                            ? string.Format("-s \"{0}\" exec-out screencap -p", _serial)
                            : string.Format("-s \"{0}\" exec-out cat /dev/graphics/fb0", _serial),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    using (Process p = Process.Start(psi))
                    using (MemoryStream ms = new MemoryStream())
                    {
                        p.StandardOutput.BaseStream.CopyTo(ms);
                        p.WaitForExit(4000);
                        byte[] data = ms.ToArray();
                        if (data.Length == 0) return null;

                        if (_useScreencap)
                        {
                            using (MemoryStream imgMs = new MemoryStream(data))
                            using (Image raw = Image.FromStream(imgMs))
                            {
                                _devW = raw.Width;
                                _devH = raw.Height;
                                return new Bitmap(raw);
                            }
                        }

                        int rowBytes = _devW * (_bpp / 8);
                        if (_devW <= 0 || _devH <= 0 || data.Length < rowBytes * _devH) return null;

                        System.Drawing.Imaging.PixelFormat pf = _bpp == 16
                            ? System.Drawing.Imaging.PixelFormat.Format16bppRgb565
                            : System.Drawing.Imaging.PixelFormat.Format32bppArgb;
                        Bitmap outBmp = new Bitmap(_devW, _devH, pf);
                        System.Drawing.Imaging.BitmapData bd = outBmp.LockBits(
                            new Rectangle(0, 0, _devW, _devH),
                            System.Drawing.Imaging.ImageLockMode.WriteOnly, pf);
                        try
                        {
                            for (int y = 0; y < _devH; y++)
                            {
                                int srcOff = y * _stride;
                                if (srcOff + rowBytes > data.Length) break;
                                System.Runtime.InteropServices.Marshal.Copy(
                                    data, srcOff, IntPtr.Add(bd.Scan0, y * bd.Stride), Math.Min(rowBytes, Math.Abs(bd.Stride)));
                            }
                        }
                        finally
                        {
                            outBmp.UnlockBits(bd);
                        }
                        return outBmp;
                    }
                }
                catch { return null; }
            });

            if (bmp != null && !IsDisposed)
            {
                Image old = _screenBox.Image;
                _screenBox.Image = bmp;
                if (old != null) old.Dispose();
            }
        }

        private Point MapToDevice(Point mousePt)
        {
            if (_screenBox.Image == null || _screenBox.ClientSize.Width <= 0 || _screenBox.ClientSize.Height <= 0)
                return Point.Empty;
            float imgW = _screenBox.Image.Width;
            float imgH = _screenBox.Image.Height;
            float boxW = _screenBox.ClientSize.Width;
            float boxH = _screenBox.ClientSize.Height;
            float scale = Math.Min(boxW / imgW, boxH / imgH);
            float drawW = imgW * scale;
            float drawH = imgH * scale;
            float offX = (boxW - drawW) / 2f;
            float offY = (boxH - drawH) / 2f;
            int dx = (int)Math.Max(0, Math.Min(imgW - 1, (mousePt.X - offX) / scale));
            int dy = (int)Math.Max(0, Math.Min(imgH - 1, (mousePt.Y - offY) / scale));
            return new Point(dx, dy);
        }

        private void OnScreenMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _downPt = MapToDevice(e.Location);
            _dragging = true;
        }

        private async void OnScreenMouseUp(object sender, MouseEventArgs e)
        {
            if (!_dragging || e.Button != MouseButtons.Left) return;
            _dragging = false;
            Point upPt = MapToDevice(e.Location);
            int dist = Math.Abs(upPt.X - _downPt.X) + Math.Abs(upPt.Y - _downPt.Y);
            if (dist < 18)
                await _adb.RunAsync(string.Format("-s \"{0}\" shell input tap {1} {2}", _serial, upPt.X, upPt.Y), null, CancellationToken.None);
            else
                await _adb.RunAsync(string.Format("-s \"{0}\" shell input swipe {1} {2} {3} {4} 250", _serial, _downPt.X, _downPt.Y, upPt.X, upPt.Y), null, CancellationToken.None);
        }
    }

    public class TwrpControlForm : Form
    {
        private readonly AdbClient _adb;
        private readonly string _serial;
        private TextBox _logBox;
        private Label _statusLbl;
        private bool _busy = false;

        public TwrpControlForm(AdbClient adb, string serial, bool dark)
        {
            _adb = adb;
            _serial = serial;
            Text = "TWRP Control Panel (Full) — " + serial;
            Size = new Size(780, 610);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = dark ? Color.FromArgb(18, 19, 24) : Color.FromArgb(244, 246, 251);
            ForeColor = dark ? Color.FromArgb(227, 226, 233) : Color.FromArgb(27, 28, 32);

            Label lblMount = new Label { Text = "Mounts:", Location = new Point(14, 14), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Button bMountData = MakeBtn("Mount /data", 86, 10, 96, dark);
            bMountData.Click += async delegate { await RunTwrpAsync("mount /data"); };
            Button bUnmountData = MakeBtn("Unmount /data", 188, 10, 108, dark);
            bUnmountData.Click += async delegate { await RunTwrpAsync("unmount /data"); };
            Button bMountSd = MakeBtn("Mount /sdcard", 302, 10, 108, dark);
            bMountSd.Click += async delegate { await RunTwrpAsync("mount /sdcard"); };
            Button bMountSys = MakeBtn("Mount /system", 416, 10, 108, dark);
            bMountSys.Click += async delegate { await RunTwrpAsync("mount /system"); };
            Button bListMounts = MakeBtn("List Mounts", 530, 10, 96, dark);
            bListMounts.Click += async delegate { await RunTwrpAsync("listmounts"); };
            Button bRemountRw = MakeBtn("Remount RW", 632, 10, 114, dark);
            bRemountRw.Click += async delegate { await RunTwrpAsync("remountrw"); };

            Label lblAct = new Label { Text = "Flash:", Location = new Point(14, 52), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Button bInstall = new Button
            {
                Text = "Install ZIP from PC",
                Location = new Point(86, 48),
                Size = new Size(148, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 141, 246),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            bInstall.Click += async delegate { await InstallZipFromPcAsync(); };
            Button bInstallPhone = MakeBtn("Install ZIP Path", 240, 48, 118, dark);
            bInstallPhone.Click += async delegate
            {
                string zp = PromptText("Install ZIP on Phone", "Enter full path on phone (e.g. /sdcard/rom.zip):", "/sdcard/", dark);
                if (!string.IsNullOrWhiteSpace(zp)) await RunTwrpAsync("install " + zp.Trim());
            };
            Button bSideload = MakeBtn("Start Sideload", 364, 48, 108, dark);
            bSideload.Click += async delegate { await RunTwrpAsync("sideload"); };
            Button bDecrypt = MakeBtn("Decrypt /data", 478, 48, 108, dark);
            bDecrypt.Click += async delegate
            {
                string pw = PromptText("Decrypt Data", "Enter lockscreen PIN / password:", "", dark);
                if (!string.IsNullOrEmpty(pw)) await RunTwrpAsync("decrypt " + pw);
            };
            Button bFixPerms = MakeBtn("Fix Perms", 592, 48, 82, dark);
            bFixPerms.Click += async delegate { await RunTwrpAsync("fixperms"); };
            Button bClearLog = MakeBtn("Clear", 680, 48, 66, dark);
            bClearLog.Click += delegate { _logBox.Clear(); };

            Label lblWipe = new Label { Text = "Wipe:", Location = new Point(14, 90), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Button bWipeCache = MakeBtn("Wipe Cache", 86, 86, 98, dark);
            bWipeCache.Click += async delegate
            {
                if (MessageBox.Show("Wipe Cache partition?", "Confirm Wipe", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    await RunTwrpAsync("wipe cache");
            };
            Button bWipeDalvik = MakeBtn("Wipe Dalvik", 190, 86, 98, dark);
            bWipeDalvik.Click += async delegate
            {
                if (MessageBox.Show("Wipe Dalvik / ART cache?", "Confirm Wipe", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    await RunTwrpAsync("wipe dalvik");
            };
            Button bWipeData = MakeBtn("Wipe Data", 294, 86, 94, dark);
            bWipeData.Click += async delegate
            {
                if (MessageBox.Show("Wipe Data (factory reset)?\n\nAll apps and app data will be erased.", "Confirm Wipe Data", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    await RunTwrpAsync("wipe data");
            };
            Button bWipeMeta = MakeBtn("Wipe Metadata", 394, 86, 114, dark);
            bWipeMeta.Click += async delegate
            {
                if (MessageBox.Show("Wipe Metadata partition?", "Confirm Wipe", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    await RunTwrpAsync("wipe metadata");
            };
            Button bFormatData = new Button
            {
                Text = "FORMAT DATA",
                Location = new Point(516, 86),
                Size = new Size(134, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(204, 56, 72),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
            bFormatData.Click += async delegate
            {
                string confirm = PromptText("DANGER: FORMAT DATA", "This ERASES ALL internal storage, photos, files, and encryption!\nType YES in all caps to confirm:", "", dark);
                if (confirm == "YES")
                    await RunTwrpAsync("format data");
                else if (confirm != null)
                    _statusLbl.Text = "Format Data cancelled (must type YES).";
            };

            Label lblBackup = new Label { Text = "Backup:", Location = new Point(14, 128), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Button bBkBoot = MakeBtn("Backup Boot", 86, 124, 102, dark);
            bBkBoot.Click += async delegate { await RunTwrpAsync("backup B"); };
            Button bBkAll = MakeBtn("Backup (S/D/C/R/B)", 194, 124, 138, dark);
            bBkAll.Click += async delegate { await RunTwrpAsync("backup SDCRB"); };
            Button bBkCustom = MakeBtn("Custom Backup...", 338, 124, 122, dark);
            bBkCustom.Click += async delegate
            {
                string opts = PromptText("TWRP Backup", "Flags (S=System D=Data C=Cache R=Recovery B=Boot A=AndroidSecure E=SDExt M=MD5):", "BR", dark);
                if (!string.IsNullOrWhiteSpace(opts)) await RunTwrpAsync("backup " + opts.Trim());
            };
            Button bRestore = MakeBtn("Restore Backup...", 466, 124, 128, dark);
            bRestore.Click += async delegate
            {
                string name = PromptText("TWRP Restore", "Enter backup folder name (inside /sdcard/TWRP/BACKUPS):", "", dark);
                if (!string.IsNullOrWhiteSpace(name)) await RunTwrpAsync("restore " + name.Trim());
            };
            Button bPrintVer = MakeBtn("Print Vars", 600, 124, 88, dark);
            bPrintVer.Click += async delegate { await RunTwrpAsync("print tw_version"); };

            Label lblReboot = new Label { Text = "Reboot:", Location = new Point(14, 166), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Button bRbSys = MakeBtn("System", 86, 162, 82, dark);
            bRbSys.Click += async delegate { await RebootAsync(""); };
            Button bRbRec = MakeBtn("Recovery", 174, 162, 88, dark);
            bRbRec.Click += async delegate { await RebootAsync("recovery"); };
            Button bRbBl = MakeBtn("Bootloader", 268, 162, 94, dark);
            bRbBl.Click += async delegate { await RebootAsync("bootloader"); };
            Button bRbFb = MakeBtn("Fastbootd", 368, 162, 92, dark);
            bRbFb.Click += async delegate { await RebootAsync("fastboot"); };
            Button bRbEdl = MakeBtn("EDL", 466, 162, 62, dark);
            bRbEdl.Click += async delegate { await RebootAsync("edl"); };
            Button bRbOff = MakeBtn("Power Off", 534, 162, 92, dark);
            bRbOff.Click += async delegate { await RebootAsync("poweroff"); };

            Label lblCmd = new Label { Text = "Command:", Location = new Point(14, 204), AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            TextBox cmdBox = new TextBox
            {
                Location = new Point(86, 201),
                Width = 576,
                BackColor = dark ? Color.FromArgb(39, 42, 54) : Color.White,
                ForeColor = ForeColor
            };
            Button bRunCmd = MakeBtn("Run", 668, 199, 78, dark);
            bRunCmd.Click += async delegate
            {
                string c = (cmdBox.Text ?? "").Trim();
                if (!string.IsNullOrEmpty(c)) await RunTwrpAsync(c);
            };
            cmdBox.KeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    string c = (cmdBox.Text ?? "").Trim();
                    if (!string.IsNullOrEmpty(c)) await RunTwrpAsync(c);
                }
            };

            _logBox = new TextBox
            {
                Location = new Point(14, 238),
                Size = new Size(732, 294),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BackColor = dark ? Color.FromArgb(14, 15, 20) : Color.FromArgb(248, 250, 253),
                ForeColor = dark ? Color.FromArgb(220, 224, 232) : Color.FromArgb(28, 32, 40),
                BorderStyle = BorderStyle.FixedSingle
            };

            _statusLbl = new Label { Text = "Ready (all TWRP CLI commands enabled).", Location = new Point(14, 540), Width = 732, Height = 22 };

            Controls.AddRange(new Control[]
            {
                lblMount, bMountData, bUnmountData, bMountSd, bMountSys, bListMounts, bRemountRw,
                lblAct, bInstall, bInstallPhone, bSideload, bDecrypt, bFixPerms, bClearLog,
                lblWipe, bWipeCache, bWipeDalvik, bWipeData, bWipeMeta, bFormatData,
                lblBackup, bBkBoot, bBkAll, bBkCustom, bRestore, bPrintVer,
                lblReboot, bRbSys, bRbRec, bRbBl, bRbFb, bRbEdl, bRbOff,
                lblCmd, cmdBox, bRunCmd,
                _logBox, _statusLbl
            });
        }

        private static string PromptText(string title, string prompt, string defaultValue, bool dark)
        {
            using (Form dlg = new Form())
            {
                dlg.Text = title;
                dlg.Size = new Size(440, 178);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                if (dark)
                {
                    dlg.BackColor = Color.FromArgb(29, 31, 40);
                    dlg.ForeColor = Color.FromArgb(227, 226, 233);
                }
                Label lbl = new Label { Text = prompt, Left = 14, Top = 12, Width = 398, Height = 40 };
                TextBox tb = new TextBox { Text = defaultValue, Left = 14, Top = 58, Width = 394 };
                Button ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 248, Top = 96, Width = 76 };
                Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 332, Top = 96, Width = 76 };
                if (dark)
                {
                    tb.BackColor = Color.FromArgb(39, 42, 54);
                    tb.ForeColor = Color.White;
                    ok.FlatStyle = FlatStyle.Flat;
                    ok.BackColor = Color.FromArgb(76, 141, 246);
                    ok.ForeColor = Color.White;
                    cancel.FlatStyle = FlatStyle.Flat;
                    cancel.BackColor = Color.FromArgb(43, 46, 59);
                    cancel.ForeColor = Color.White;
                }
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                dlg.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
                return dlg.ShowDialog() == DialogResult.OK ? tb.Text : null;
            }
        }

        private static Button MakeBtn(string text, int x, int y, int w, bool dark)
        {
            return new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = dark ? Color.FromArgb(43, 46, 59) : Color.FromArgb(232, 238, 248),
                ForeColor = dark ? Color.White : Color.FromArgb(27, 28, 32)
            };
        }

        private void AppendLog(string msg)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)delegate { AppendLog(msg); }); } catch { }
                return;
            }
            _logBox.AppendText(msg + Environment.NewLine);
        }

        private async Task RunTwrpAsync(string subCmd)
        {
            if (_busy) return;
            _busy = true;
            _statusLbl.Text = "Running: twrp " + subCmd + "...";
            AppendLog("> twrp " + subCmd);
            try
            {
                AdbResult res = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"twrp {1}\"", _serial, subCmd), AppendLog, CancellationToken.None);
                _statusLbl.Text = res.ExitCode == 0 ? "Done: twrp " + subCmd : "Finished with exit code " + res.ExitCode;
            }
            finally
            {
                _busy = false;
            }
        }

        private async Task InstallZipFromPcAsync()
        {
            if (_busy) return;
            using (OpenFileDialog ofd = new OpenFileDialog { Title = "Select ZIP to Install in TWRP", Filter = "ZIP Packages (*.zip)|*.zip|All Files|*.*" })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                _busy = true;
                string remoteZip = "/tmp/zest_install.zip";
                try
                {
                    _statusLbl.Text = "Pushing " + Path.GetFileName(ofd.FileName) + " to /tmp...";
                    AppendLog("> Pushing " + ofd.FileName + " -> " + remoteZip);
                    AdbResult push = await _adb.PushAsync(_serial, ofd.FileName, remoteZip, AppendLog, CancellationToken.None);
                    if (push.ExitCode != 0)
                    {
                        _statusLbl.Text = "Push failed (exit " + push.ExitCode + ").";
                        return;
                    }
                    _statusLbl.Text = "Installing ZIP via TWRP...";
                    AppendLog("> twrp install " + remoteZip);
                    AdbResult inst = await _adb.RunAsync(string.Format("-s \"{0}\" shell \"twrp install {1}\"", _serial, remoteZip), AppendLog, CancellationToken.None);
                    await _adb.RunAsync(string.Format("-s \"{0}\" shell \"rm -f {1}\"", _serial, remoteZip), null, CancellationToken.None);
                    _statusLbl.Text = inst.ExitCode == 0 ? "Install finished!" : "Install exited with code " + inst.ExitCode;
                }
                finally
                {
                    _busy = false;
                }
            }
        }

        private async Task RebootAsync(string target)
        {
            string label = string.IsNullOrEmpty(target) ? "System" : target;
            if (MessageBox.Show("Reboot phone to " + label + "?", "Confirm Reboot", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string cmd = string.IsNullOrEmpty(target)
                ? string.Format("-s \"{0}\" reboot", _serial)
                : string.Format("-s \"{0}\" shell \"twrp reboot {1}\"", _serial, target);
            await _adb.RunAsync(cmd, AppendLog, CancellationToken.None);
            Close();
        }
    }
}
