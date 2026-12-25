using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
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

        private static string FindScrcpyPath()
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
}
