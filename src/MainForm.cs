using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ADBFileTransfer
{
    public class DoubleBufferedListView : ListView
    {
        public DoubleBufferedListView()
        {
            DoubleBuffered = true;
        }
    }

    public class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly AdbClient _adb = new AdbClient();
        private CancellationTokenSource _cts;
        private bool _isDarkMode = true;
        private bool _logVisible = true;

        private Panel _topPanel;
        private Panel _bottomPanel;
        private Panel _localHeader;
        private Panel _remoteHeader;
        private SplitContainer _split;
        private Label _devLbl;
        private Label _localTitle;
        private Label _remoteTitle;
        private Label _storageLabel;
        private Label _brandLabel;

        private ComboBox _deviceCombo;
        private Button _refreshDevicesBtn;
        private Button _wirelessBtn;
        private Button _installApkBtn;
        private Button _themeBtn;
        private Label _statusBadge;

        private TextBox _localPathBox;
        private TextBox _localFilterBox;
        private Button _localUpBtn;
        private Button _localBrowseBtn;
        private CheckBox _localSelectAll;
        private Label _localCountLabel;
        private DoubleBufferedListView _localList;

        private TextBox _remotePathBox;
        private TextBox _remoteFilterBox;
        private Button _remoteUpBtn;
        private Button _remoteRefreshBtn;
        private Button _remoteNewFolderBtn;
        private Button _remoteRenameBtn;
        private Button _remoteDeleteBtn;
        private ComboBox _remoteQuickNav;
        private CheckBox _remoteSelectAll;
        private Label _remoteCountLabel;
        private DoubleBufferedListView _remoteList;

        private Button _pushBtn;
        private Button _pullBtn;
        private CheckBox _turboTarCheck;
        private Button _cancelBtn;
        private Button _toggleLogBtn;
        private ProgressBar _progressBar;
        private Label _progressLabel;
        private Label _speedLabel;
        private TextBox _logBox;

        private string _currentLocalPath;
        private string _currentRemotePath = "/sdcard";
        private bool _suppressCheckEvents = false;
        private readonly List<FileSystemInfo> _allLocalEntries = new List<FileSystemInfo>();
        private readonly List<RemoteEntry> _allRemoteEntries = new List<RemoteEntry>();

        // Live transfer tracking
        private System.Windows.Forms.Timer _progressTimer;
        private Stopwatch _transferWatch = new Stopwatch();
        private string _activeTransferLabel = "";
        private string _activeLocalTarget = "";
        private string _activeRemoteTarget = "";
        private string _activeSerial = "";
        private bool _isPullActive = false;
        private long _totalTransferBytes = 0;
        private long _remoteWrittenBytes = 0;
        private long _lastSampleBytes = 0;
        private double _lastSampleSec = 0;
        private bool _pollingRemote = false;

        public MainForm()
        {
            InitializeUi();
            ApplyTheme(_isDarkMode);
            _currentLocalPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            LoadLocalDirectory(_currentLocalPath);
            Shown += async delegate { await RefreshDevicesAsync(); };
        }

        private void InitializeUi()
        {
            Text = "ADB File Transfer — By-Mrutyu";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = new Size(1220, 790);
            MinimumSize = new Size(980, 620);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);

            // Top bar
            _topPanel = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(12, 10, 12, 10) };
            _devLbl = new Label { Text = "Device:", AutoSize = true, Location = new Point(12, 18), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            _deviceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(72, 14), Width = 290 };
            _deviceCombo.SelectedIndexChanged += async delegate
            {
                await LoadRemoteDirectoryAsync(_currentRemotePath);
                await UpdateStorageInfoAsync();
            };

            _refreshDevicesBtn = CreateButton("Refresh", 370, 13, 76);
            _refreshDevicesBtn.Click += async delegate { await RefreshDevicesAsync(); };

            _wirelessBtn = CreateButton("Wi-Fi ADB", 452, 13, 90);
            _wirelessBtn.Click += async delegate { await ConnectWirelessAsync(); };

            _installApkBtn = CreateButton("Install APK", 548, 13, 96);
            _installApkBtn.Click += async delegate { await InstallApkDialogAsync(); };

            _statusBadge = new Label
            {
                Text = "Checking...",
                AutoSize = true,
                Location = new Point(656, 18),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };

            _storageLabel = new Label
            {
                Text = "",
                AutoSize = false,
                Width = 230,
                Height = 22,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(850, 17),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9f)
            };

            _themeBtn = CreateButton("Light Mode", 1090, 13, 100);
            _themeBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _themeBtn.Click += delegate
            {
                _isDarkMode = !_isDarkMode;
                ApplyTheme(_isDarkMode);
            };

            _topPanel.Controls.AddRange(new Control[]
            {
                _devLbl, _deviceCombo, _refreshDevicesBtn, _wirelessBtn, _installApkBtn,
                _statusBadge, _storageLabel, _themeBtn
            });

            // Bottom transfer bar + progress + log
            _bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 225, Padding = new Padding(12, 8, 12, 10) };

            Panel actionBar = new Panel { Dock = DockStyle.Top, Height = 42 };
            _pushBtn = CreateAccentButton("Send to Phone  ->", 0, 5, 150, Color.FromArgb(0, 120, 212));
            _pushBtn.Click += async delegate { await PushSelectedAsync(); };

            _pullBtn = CreateAccentButton("<-  Copy to PC", 158, 5, 150, Color.FromArgb(16, 134, 56));
            _pullBtn.Click += async delegate { await PullSelectedAsync(); };

            _turboTarCheck = new CheckBox
            {
                Text = "Fast Folder Mode (.tar for many small files)",
                AutoSize = true,
                Location = new Point(324, 11)
            };

            _cancelBtn = CreateButton("Cancel", 630, 7, 80);
            _cancelBtn.Enabled = false;
            _cancelBtn.Click += delegate { if (_cts != null) _cts.Cancel(); };

            _toggleLogBtn = CreateButton("Hide Log", 980, 7, 84);
            _toggleLogBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _toggleLogBtn.Click += delegate { ToggleLogPanel(); };

            _brandLabel = new Label
            {
                Text = "By-Mrutyu",
                AutoSize = false,
                Width = 105,
                Height = 27,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(1072, 7),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };

            actionBar.Controls.AddRange(new Control[] { _pushBtn, _pullBtn, _turboTarCheck, _cancelBtn, _toggleLogBtn, _brandLabel });

            Panel progressPanel = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(0, 2, 0, 6) };
            Panel progressTextRow = new Panel { Dock = DockStyle.Top, Height = 22 };
            _progressLabel = new Label
            {
                Text = "Ready (0%)",
                Dock = DockStyle.Left,
                AutoSize = false,
                Width = 680,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _speedLabel = new Label
            {
                Text = "Write Speed: -- MB/s",
                Dock = DockStyle.Right,
                AutoSize = false,
                Width = 280,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            progressTextRow.Controls.Add(_progressLabel);
            progressTextRow.Controls.Add(_speedLabel);

            _progressBar = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous
            };
            progressPanel.Controls.Add(_progressBar);
            progressPanel.Controls.Add(progressTextRow);

            _logBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BorderStyle = BorderStyle.FixedSingle
            };

            _bottomPanel.Controls.Add(_logBox);
            _bottomPanel.Controls.Add(progressPanel);
            _bottomPanel.Controls.Add(actionBar);

            // Split container
            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 8,
                Padding = new Padding(12, 8, 12, 0)
            };
            Load += delegate { _split.SplitterDistance = _split.Width / 2; };

            // Left: PC Pane
            _localHeader = new Panel { Dock = DockStyle.Top, Height = 92, Padding = new Padding(8, 6, 8, 4) };
            _localTitle = new Label { Text = "Your Computer (PC)", AutoSize = true, Location = new Point(8, 7), Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            _localSelectAll = new CheckBox { Text = "Select All", AutoSize = true, Location = new Point(165, 8) };
            _localSelectAll.CheckedChanged += delegate { ToggleAllChecked(_localList, _localSelectAll.Checked); };
            _localCountLabel = new Label { Text = "0 checked", AutoSize = true, Location = new Point(256, 9) };

            _localUpBtn = CreateButton("Up", 8, 33, 46);
            _localUpBtn.Click += delegate { NavigateLocalUp(); };
            _localPathBox = new TextBox { Location = new Point(60, 34), Width = 420, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _localPathBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; LoadLocalDirectory(_localPathBox.Text.Trim()); }
            };
            _localBrowseBtn = CreateButton("Browse...", 486, 33, 82);
            _localBrowseBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _localBrowseBtn.Click += delegate { BrowseLocalFolder(); };

            Label localFilterLbl = new Label { Text = "Filter:", AutoSize = true, Location = new Point(8, 66) };
            _localFilterBox = new TextBox { Location = new Point(60, 63), Width = 508, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _localFilterBox.TextChanged += delegate { RenderLocalEntries(); };

            _localHeader.Controls.AddRange(new Control[]
            {
                _localTitle, _localSelectAll, _localCountLabel,
                _localUpBtn, _localPathBox, _localBrowseBtn,
                localFilterLbl, _localFilterBox
            });

            _localList = CreateFileListView("Name (double-click folder to open)");
            _localList.DoubleClick += delegate { OpenSelectedLocal(); };
            _localList.ItemChecked += delegate { UpdateSelectionCount(_localList, _localCountLabel); };
            _localList.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Back) NavigateLocalUp();
                else if (e.KeyCode == Keys.F5) LoadLocalDirectory(_currentLocalPath);
                else if (e.KeyCode == Keys.Enter) OpenSelectedLocal();
            };
            _localList.ContextMenuStrip = BuildLocalContextMenu();

            _split.Panel1.Controls.Add(_localList);
            _split.Panel1.Controls.Add(_localHeader);

            // Right: Phone Pane
            _remoteHeader = new Panel { Dock = DockStyle.Top, Height = 92, Padding = new Padding(8, 6, 8, 4) };
            _remoteTitle = new Label { Text = "Android Phone (Drop files here)", AutoSize = true, Location = new Point(8, 7), Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            _remoteSelectAll = new CheckBox { Text = "Select All", AutoSize = true, Location = new Point(235, 8) };
            _remoteSelectAll.CheckedChanged += delegate { ToggleAllChecked(_remoteList, _remoteSelectAll.Checked); };
            _remoteCountLabel = new Label { Text = "0 checked", AutoSize = true, Location = new Point(324, 9) };

            _remoteQuickNav = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(422, 5), Width = 148, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _remoteQuickNav.Items.AddRange(new object[] { "Quick Jump...", "Internal Storage (/sdcard)", "Downloads", "Camera (DCIM)", "Documents" });
            _remoteQuickNav.SelectedIndex = 0;
            _remoteQuickNav.SelectedIndexChanged += async delegate { await HandleQuickNavAsync(); };

            _remoteUpBtn = CreateButton("Up", 8, 33, 46);
            _remoteUpBtn.Click += async delegate { await NavigateRemoteUpAsync(); };
            _remotePathBox = new TextBox { Text = _currentRemotePath, Location = new Point(60, 34), Width = 232, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _remotePathBox.KeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadRemoteDirectoryAsync(_remotePathBox.Text.Trim()); }
            };
            _remoteNewFolderBtn = CreateButton("+ Folder", 298, 33, 72);
            _remoteNewFolderBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteNewFolderBtn.Click += async delegate { await CreateRemoteFolderAsync(); };

            _remoteRenameBtn = CreateButton("Rename", 374, 33, 66);
            _remoteRenameBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteRenameBtn.Click += async delegate { await RenameRemoteSelectedAsync(); };

            _remoteDeleteBtn = CreateButton("Delete", 444, 33, 60);
            _remoteDeleteBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteDeleteBtn.Click += async delegate { await DeleteRemoteSelectedAsync(); };

            _remoteRefreshBtn = CreateButton("Reload", 508, 33, 62);
            _remoteRefreshBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteRefreshBtn.Click += async delegate { await LoadRemoteDirectoryAsync(_currentRemotePath); };

            Label remoteFilterLbl = new Label { Text = "Filter:", AutoSize = true, Location = new Point(8, 66) };
            _remoteFilterBox = new TextBox { Location = new Point(60, 63), Width = 510, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _remoteFilterBox.TextChanged += delegate { RenderRemoteEntries(); };

            _remoteHeader.Controls.AddRange(new Control[]
            {
                _remoteTitle, _remoteSelectAll, _remoteCountLabel, _remoteQuickNav,
                _remoteUpBtn, _remotePathBox, _remoteNewFolderBtn, _remoteRenameBtn, _remoteDeleteBtn, _remoteRefreshBtn,
                remoteFilterLbl, _remoteFilterBox
            });

            _remoteList = CreateFileListView("Name (double-click folder to open)");
            _remoteList.AllowDrop = true;
            _remoteList.DoubleClick += async delegate { await OpenSelectedRemoteAsync(); };
            _remoteList.ItemChecked += delegate { UpdateSelectionCount(_remoteList, _remoteCountLabel); };
            _remoteList.KeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Back) await NavigateRemoteUpAsync();
                else if (e.KeyCode == Keys.F5) await LoadRemoteDirectoryAsync(_currentRemotePath);
                else if (e.KeyCode == Keys.Delete) await DeleteRemoteSelectedAsync();
                else if (e.KeyCode == Keys.Enter) await OpenSelectedRemoteAsync();
            };
            _remoteList.ContextMenuStrip = BuildRemoteContextMenu();
            _remoteList.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            _remoteList.DragDrop += async delegate(object s, DragEventArgs e)
            {
                string[] dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (dropped != null && dropped.Length > 0) await PushPathsAsync(dropped);
            };

            _split.Panel2.Controls.Add(_remoteList);
            _split.Panel2.Controls.Add(_remoteHeader);

            Controls.Add(_split);
            Controls.Add(_bottomPanel);
            Controls.Add(_topPanel);

            _progressTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _progressTimer.Tick += delegate { UpdateLiveProgressTick(); };
        }

        private ContextMenuStrip BuildLocalContextMenu()
        {
            ContextMenuStrip cms = new ContextMenuStrip();
            cms.Items.Add("Send to Phone (->)", null, async delegate { await PushSelectedAsync(); });
            cms.Items.Add("Install APK on Phone", null, async delegate { await InstallSelectedApkAsync(); });
            cms.Items.Add(new ToolStripSeparator());
            cms.Items.Add("Open Folder", null, delegate { OpenSelectedLocal(); });
            cms.Items.Add("Copy Path", null, delegate
            {
                if (_localList.SelectedItems.Count > 0)
                {
                    FileSystemInfo fsi = _localList.SelectedItems[0].Tag as FileSystemInfo;
                    if (fsi != null) Clipboard.SetText(fsi.FullName);
                }
            });
            cms.Items.Add("Refresh (F5)", null, delegate { LoadLocalDirectory(_currentLocalPath); });
            return cms;
        }

        private ContextMenuStrip BuildRemoteContextMenu()
        {
            ContextMenuStrip cms = new ContextMenuStrip();
            cms.Items.Add("Copy to PC (<-)", null, async delegate { await PullSelectedAsync(); });
            cms.Items.Add(new ToolStripSeparator());
            cms.Items.Add("Open Folder", null, async delegate { await OpenSelectedRemoteAsync(); });
            cms.Items.Add("New Folder...", null, async delegate { await CreateRemoteFolderAsync(); });
            cms.Items.Add("Rename...", null, async delegate { await RenameRemoteSelectedAsync(); });
            cms.Items.Add("Delete", null, async delegate { await DeleteRemoteSelectedAsync(); });
            cms.Items.Add(new ToolStripSeparator());
            cms.Items.Add("Copy Phone Path", null, delegate
            {
                if (_remoteList.SelectedItems.Count > 0)
                {
                    RemoteEntry entry = _remoteList.SelectedItems[0].Tag as RemoteEntry;
                    if (entry != null) Clipboard.SetText(entry.FullPath);
                }
            });
            cms.Items.Add("Refresh (F5)", null, async delegate { await LoadRemoteDirectoryAsync(_currentRemotePath); });
            return cms;
        }

        private void ToggleLogPanel()
        {
            _logVisible = !_logVisible;
            _logBox.Visible = _logVisible;
            _bottomPanel.Height = _logVisible ? 225 : 104;
            _toggleLogBtn.Text = _logVisible ? "Hide Log" : "Show Log";
        }

        private static Button CreateButton(string text, int x, int y, int width)
        {
            Button btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, 28),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 1;
            return btn;
        }

        private static Button CreateAccentButton(string text, int x, int y, int width, Color bg)
        {
            Button btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private static DoubleBufferedListView CreateFileListView(string firstColTitle)
        {
            DoubleBufferedListView lv = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = true,
                BorderStyle = BorderStyle.FixedSingle
            };
            lv.Columns.Add(firstColTitle, 300);
            lv.Columns.Add("Size", 95, HorizontalAlignment.Right);
            lv.Columns.Add("Modified", 135);
            return lv;
        }

        private void ApplyTheme(bool dark)
        {
            try
            {
                int val = dark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref val, sizeof(int));
            }
            catch { }

            Color formBg = dark ? Color.FromArgb(20, 22, 28) : Color.FromArgb(242, 244, 248);
            Color cardBg = dark ? Color.FromArgb(30, 33, 42) : Color.White;
            Color listBg = dark ? Color.FromArgb(25, 27, 34) : Color.White;
            Color inputBg = dark ? Color.FromArgb(40, 44, 54) : Color.White;
            Color btnBg = dark ? Color.FromArgb(46, 51, 63) : Color.FromArgb(248, 249, 251);
            Color btnHover = dark ? Color.FromArgb(60, 67, 82) : Color.FromArgb(232, 236, 243);
            Color btnBorder = dark ? Color.FromArgb(66, 73, 89) : Color.FromArgb(205, 210, 220);
            Color textFg = dark ? Color.FromArgb(234, 237, 243) : Color.FromArgb(28, 32, 40);
            Color mutedFg = dark ? Color.FromArgb(158, 166, 180) : Color.DimGray;
            Color accentFg = dark ? Color.FromArgb(90, 178, 255) : Color.FromArgb(0, 102, 180);

            BackColor = formBg;
            ForeColor = textFg;
            _topPanel.BackColor = cardBg;
            _bottomPanel.BackColor = formBg;
            _split.BackColor = formBg;
            _localHeader.BackColor = cardBg;
            _remoteHeader.BackColor = cardBg;

            _devLbl.ForeColor = textFg;
            _localTitle.ForeColor = textFg;
            _remoteTitle.ForeColor = textFg;
            _localSelectAll.ForeColor = textFg;
            _remoteSelectAll.ForeColor = textFg;
            _turboTarCheck.ForeColor = textFg;
            _localCountLabel.ForeColor = mutedFg;
            _remoteCountLabel.ForeColor = mutedFg;
            _storageLabel.ForeColor = mutedFg;
            _brandLabel.ForeColor = accentFg;
            _progressLabel.ForeColor = textFg;
            _speedLabel.ForeColor = accentFg;

            _localList.BackColor = listBg;
            _localList.ForeColor = textFg;
            _remoteList.BackColor = listBg;
            _remoteList.ForeColor = textFg;

            foreach (Control c in _localHeader.Controls)
            {
                if (c is Label && c != _localTitle && c != _localCountLabel) c.ForeColor = mutedFg;
            }
            foreach (Control c in _remoteHeader.Controls)
            {
                if (c is Label && c != _remoteTitle && c != _remoteCountLabel) c.ForeColor = mutedFg;
            }

            foreach (TextBox tb in new[] { _localPathBox, _remotePathBox, _localFilterBox, _remoteFilterBox })
            {
                tb.BackColor = inputBg;
                tb.ForeColor = textFg;
                tb.BorderStyle = BorderStyle.FixedSingle;
            }
            foreach (ComboBox cb in new[] { _deviceCombo, _remoteQuickNav })
            {
                cb.BackColor = inputBg;
                cb.ForeColor = textFg;
                cb.FlatStyle = FlatStyle.Flat;
            }
            foreach (Button btn in new[]
            {
                _refreshDevicesBtn, _wirelessBtn, _installApkBtn, _themeBtn,
                _localUpBtn, _localBrowseBtn,
                _remoteUpBtn, _remoteNewFolderBtn, _remoteRenameBtn, _remoteDeleteBtn, _remoteRefreshBtn,
                _cancelBtn, _toggleLogBtn
            })
            {
                btn.BackColor = btnBg;
                btn.ForeColor = textFg;
                btn.FlatAppearance.BorderColor = btnBorder;
                btn.FlatAppearance.MouseOverBackColor = btnHover;
            }

            _logBox.BackColor = dark ? Color.FromArgb(14, 16, 20) : Color.FromArgb(24, 26, 30);
            _logBox.ForeColor = Color.FromArgb(220, 224, 230);
            _themeBtn.Text = dark ? "Light Mode" : "Dark Mode";
        }

        private void ToggleAllChecked(ListView lv, bool check)
        {
            _suppressCheckEvents = true;
            lv.BeginUpdate();
            foreach (ListViewItem item in lv.Items) item.Checked = check;
            lv.EndUpdate();
            _suppressCheckEvents = false;
            UpdateSelectionCount(lv, lv == _localList ? _localCountLabel : _remoteCountLabel);
        }

        private void UpdateSelectionCount(ListView lv, Label lbl)
        {
            if (_suppressCheckEvents) return;
            lbl.Text = string.Format("{0} checked", lv.CheckedItems.Count);
        }

        private void Log(string msg)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(Log), msg);
                return;
            }
            _logBox.AppendText(string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, msg, Environment.NewLine));
        }

        private void SetTransferUi(bool busy)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<bool>(SetTransferUi), busy);
                return;
            }
            _pushBtn.Enabled = !busy;
            _pullBtn.Enabled = !busy;
            _installApkBtn.Enabled = !busy;
            _cancelBtn.Enabled = busy;
            if (!busy) _progressTimer.Stop();
        }

        private void StartProgressTracking(string label, long totalBytes, bool isPull, string localTarget, string serial, string remoteTarget)
        {
            _activeTransferLabel = label;
            _totalTransferBytes = totalBytes;
            _isPullActive = isPull;
            _activeLocalTarget = localTarget;
            _activeSerial = serial;
            _activeRemoteTarget = remoteTarget;
            _remoteWrittenBytes = 0;
            _lastSampleBytes = 0;
            _lastSampleSec = 0;
            _pollingRemote = false;
            _transferWatch.Restart();
            _progressBar.Style = ProgressBarStyle.Marquee;
            _progressBar.Value = 0;
            _progressLabel.Text = label + " 0%";
            _speedLabel.Text = "Write Speed: starting...";
            _progressTimer.Start();
        }

        private void FinishProgressTracking(bool success, long bytesDone)
        {
            _progressTimer.Stop();
            _transferWatch.Stop();
            _progressBar.Style = ProgressBarStyle.Continuous;
            double sec = Math.Max(_transferWatch.Elapsed.TotalSeconds, 0.01);
            double mbps = (bytesDone / (1024.0 * 1024.0)) / sec;

            if (success)
            {
                _progressBar.Value = 100;
                _progressLabel.Text = "Done (100%)";
                _speedLabel.Text = bytesDone > 0 ? string.Format("Avg Speed: {0:F1} MB/s", mbps) : "Complete";
            }
            else
            {
                _progressBar.Value = 0;
                _progressLabel.Text = "Stopped / Failed";
            }
        }

        private async void UpdateLiveProgressTick()
        {
            double elapsed = _transferWatch.Elapsed.TotalSeconds;
            long written = 0;

            if (_isPullActive)
            {
                if (!string.IsNullOrEmpty(_activeLocalTarget)) written = GetLocalPathSize(_activeLocalTarget);
            }
            else
            {
                if (!_pollingRemote && !string.IsNullOrEmpty(_activeSerial) && !string.IsNullOrEmpty(_activeRemoteTarget))
                {
                    _pollingRemote = true;
                    try
                    {
                        long rSize = await _adb.GetRemoteSizeBytesAsync(_activeSerial, _activeRemoteTarget, CancellationToken.None);
                        if (rSize > _remoteWrittenBytes) _remoteWrittenBytes = rSize;
                    }
                    catch { }
                    finally { _pollingRemote = false; }
                }
                written = _remoteWrittenBytes;
            }

            if (written > 0 && _totalTransferBytes > 0)
            {
                if (_progressBar.Style != ProgressBarStyle.Continuous) _progressBar.Style = ProgressBarStyle.Continuous;
                int pct = (int)Math.Min(99, (written * 100L) / _totalTransferBytes);
                _progressBar.Value = pct;
                _progressLabel.Text = string.Format("{0} {1}% ({2} / {3})", _activeTransferLabel, pct, FormatSize(written), FormatSize(_totalTransferBytes));

                double dt = elapsed - _lastSampleSec;
                if (dt >= 0.3)
                {
                    long db = Math.Max(0, written - _lastSampleBytes);
                    double instMbps = (db / (1024.0 * 1024.0)) / dt;
                    double avgMbps = (written / (1024.0 * 1024.0)) / Math.Max(elapsed, 0.1);
                    double showMbps = instMbps > 0.1 ? instMbps : avgMbps;
                    _speedLabel.Text = string.Format("Write Speed: {0:F1} MB/s", showMbps);
                    _lastSampleBytes = written;
                    _lastSampleSec = elapsed;
                }
            }
            else if (written > 0)
            {
                _progressLabel.Text = string.Format("{0} {1}", _activeTransferLabel, FormatSize(written));
            }
        }

        private void HandleAdbOutputLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            Match sm = Regex.Match(line, @"(\d+(\.\d+)?)\s*MB/s");
            if (sm.Success)
            {
                BeginInvoke(new Action(delegate { _speedLabel.Text = "Avg Speed: " + sm.Groups[1].Value + " MB/s"; }));
            }
            Log(line);
        }

        private AdbDevice SelectedDevice()
        {
            return _deviceCombo.SelectedItem as AdbDevice;
        }

        private async Task RefreshDevicesAsync()
        {
            try
            {
                List<AdbDevice> devices = await _adb.GetDevicesAsync(CancellationToken.None);
                _deviceCombo.Items.Clear();
                foreach (AdbDevice d in devices) _deviceCombo.Items.Add(d);
                if (_deviceCombo.Items.Count > 0)
                {
                    _deviceCombo.SelectedIndex = 0;
                    AdbDevice first = devices[0];
                    if (first.State == "device")
                    {
                        _statusBadge.Text = "Connected";
                        _statusBadge.ForeColor = Color.FromArgb(46, 204, 113);
                    }
                    else
                    {
                        _statusBadge.Text = "State: " + first.State;
                        _statusBadge.ForeColor = Color.FromArgb(241, 196, 15);
                    }
                    Log(string.Format("Found {0} device(s).", devices.Count));
                    await UpdateStorageInfoAsync();
                }
                else
                {
                    _remoteList.Items.Clear();
                    _storageLabel.Text = "";
                    _statusBadge.Text = "Not Connected";
                    _statusBadge.ForeColor = Color.FromArgb(231, 76, 60);
                    Log("No phone detected. Enable USB Debugging and plug in USB.");
                }
            }
            catch (Exception ex)
            {
                _statusBadge.Text = "ADB Error";
                _statusBadge.ForeColor = Color.FromArgb(231, 76, 60);
                Log("Device scan error: " + ex.Message);
            }
        }

        private async Task UpdateStorageInfoAsync()
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device") { _storageLabel.Text = ""; return; }
            try
            {
                _storageLabel.Text = await _adb.GetStorageSummaryAsync(dev.Serial, CancellationToken.None);
            }
            catch { _storageLabel.Text = ""; }
        }

        private async Task ConnectWirelessAsync()
        {
            string host = PromptInput("Connect over Wi-Fi", "Enter phone IP:Port (from Wireless Debugging):", "", _isDarkMode);
            if (string.IsNullOrWhiteSpace(host)) return;
            Log("Connecting to " + host + "...");
            AdbResult res = await _adb.ConnectWirelessAsync(host, CancellationToken.None);
            Log((res.StdOut + " " + res.StdErr).Trim());
            await RefreshDevicesAsync();
        }

        private async Task HandleQuickNavAsync()
        {
            int idx = _remoteQuickNav.SelectedIndex;
            if (idx <= 0) return;
            string target = "/sdcard";
            if (idx == 2) target = "/sdcard/Download";
            else if (idx == 3) target = "/sdcard/DCIM";
            else if (idx == 4) target = "/sdcard/Documents";
            _remoteQuickNav.SelectedIndex = 0;
            await LoadRemoteDirectoryAsync(target);
        }

        private void LoadLocalDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                Log("PC folder not found: " + path);
                return;
            }
            try
            {
                _currentLocalPath = Path.GetFullPath(path);
                _localPathBox.Text = _currentLocalPath;
                _allLocalEntries.Clear();
                DirectoryInfo di = new DirectoryInfo(_currentLocalPath);
                foreach (DirectoryInfo sub in di.GetDirectories()) _allLocalEntries.Add(sub);
                foreach (FileInfo fi in di.GetFiles()) _allLocalEntries.Add(fi);
                RenderLocalEntries();
            }
            catch (Exception ex)
            {
                Log("Cannot read PC folder: " + ex.Message);
            }
        }

        private void RenderLocalEntries()
        {
            string q = (_localFilterBox.Text ?? "").Trim();
            _suppressCheckEvents = true;
            _localSelectAll.Checked = false;
            _localList.BeginUpdate();
            _localList.Items.Clear();

            foreach (FileSystemInfo fsi in _allLocalEntries)
            {
                if (!string.IsNullOrEmpty(q) && fsi.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                DirectoryInfo sub = fsi as DirectoryInfo;
                if (sub != null)
                {
                    ListViewItem item = new ListViewItem("[Folder] " + sub.Name);
                    item.SubItems.Add("<Folder>");
                    item.SubItems.Add(sub.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                    item.Tag = sub;
                    _localList.Items.Add(item);
                }
                else
                {
                    FileInfo fi = fsi as FileInfo;
                    ListViewItem item = new ListViewItem(fi.Name);
                    item.SubItems.Add(FormatSize(fi.Length));
                    item.SubItems.Add(fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                    item.Tag = fi;
                    _localList.Items.Add(item);
                }
            }
            _localList.EndUpdate();
            _suppressCheckEvents = false;
            UpdateSelectionCount(_localList, _localCountLabel);
        }

        private void NavigateLocalUp()
        {
            DirectoryInfo parent = Directory.GetParent(_currentLocalPath);
            if (parent != null) LoadLocalDirectory(parent.FullName);
        }

        private void BrowseLocalFolder()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.SelectedPath = _currentLocalPath;
                if (fbd.ShowDialog(this) == DialogResult.OK) LoadLocalDirectory(fbd.SelectedPath);
            }
        }

        private void OpenSelectedLocal()
        {
            if (_localList.SelectedItems.Count == 0) return;
            DirectoryInfo di = _localList.SelectedItems[0].Tag as DirectoryInfo;
            if (di != null) LoadLocalDirectory(di.FullName);
        }

        private async Task LoadRemoteDirectoryAsync(string path)
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device")
            {
                _remoteList.Items.Clear();
                return;
            }

            try
            {
                _currentRemotePath = string.IsNullOrWhiteSpace(path) ? "/sdcard" : path.Trim();
                _remotePathBox.Text = _currentRemotePath;
                List<RemoteEntry> entries = await _adb.ListDirectoryAsync(dev.Serial, _currentRemotePath, CancellationToken.None);
                _allRemoteEntries.Clear();
                _allRemoteEntries.AddRange(entries);
                RenderRemoteEntries();
            }
            catch (Exception ex)
            {
                Log("Phone folder error: " + ex.Message);
            }
        }

        private void RenderRemoteEntries()
        {
            string q = (_remoteFilterBox.Text ?? "").Trim();
            _suppressCheckEvents = true;
            _remoteSelectAll.Checked = false;
            _remoteList.BeginUpdate();
            _remoteList.Items.Clear();

            foreach (RemoteEntry e in _allRemoteEntries)
            {
                if (!string.IsNullOrEmpty(q) && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string display = e.IsDirectory ? "[Folder] " + e.Name : e.Name;
                ListViewItem item = new ListViewItem(display);
                item.SubItems.Add(e.IsDirectory ? "<Folder>" : FormatSize(e.Size));
                item.SubItems.Add(e.Modified);
                item.Tag = e;
                _remoteList.Items.Add(item);
            }
            _remoteList.EndUpdate();
            _suppressCheckEvents = false;
            UpdateSelectionCount(_remoteList, _remoteCountLabel);
        }

        private async Task NavigateRemoteUpAsync()
        {
            if (_currentRemotePath == "/" || string.IsNullOrEmpty(_currentRemotePath)) return;
            string trimmed = _currentRemotePath.TrimEnd('/');
            int idx = trimmed.LastIndexOf('/');
            string parent = idx <= 0 ? "/" : trimmed.Substring(0, idx);
            await LoadRemoteDirectoryAsync(parent);
        }

        private async Task OpenSelectedRemoteAsync()
        {
            if (_remoteList.SelectedItems.Count == 0) return;
            RemoteEntry entry = _remoteList.SelectedItems[0].Tag as RemoteEntry;
            if (entry != null && entry.IsDirectory) await LoadRemoteDirectoryAsync(entry.FullPath);
        }

        private async Task CreateRemoteFolderAsync()
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device") return;
            string name = PromptInput("New Folder on Phone", "Enter folder name:", "", _isDarkMode);
            if (string.IsNullOrWhiteSpace(name)) return;
            string target = _currentRemotePath.TrimEnd('/') + "/" + name.Trim();
            await _adb.CreateDirectoryAsync(dev.Serial, target, CancellationToken.None);
            Log("Created folder: " + target);
            await LoadRemoteDirectoryAsync(_currentRemotePath);
        }

        private async Task RenameRemoteSelectedAsync()
        {
            AdbDevice dev = SelectedDevice();
            List<ListViewItem> targets = GetTargetItems(_remoteList);
            if (dev == null || dev.State != "device" || targets.Count == 0) return;
            RemoteEntry entry = targets[0].Tag as RemoteEntry;
            if (entry == null) return;

            string newName = PromptInput("Rename on Phone", "Enter new name:", entry.Name, _isDarkMode);
            if (string.IsNullOrWhiteSpace(newName) || newName.Trim() == entry.Name) return;

            string newPath = _currentRemotePath.TrimEnd('/') + "/" + newName.Trim();
            AdbResult res = await _adb.RenameAsync(dev.Serial, entry.FullPath, newPath, CancellationToken.None);
            if (res.ExitCode == 0) Log("Renamed: " + entry.Name + " -> " + newName.Trim());
            else Log("Rename failed: " + res.StdErr);
            await LoadRemoteDirectoryAsync(_currentRemotePath);
        }

        private async Task InstallApkDialogAsync()
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device")
            {
                Log("Connect your phone with USB Debugging first.");
                return;
            }
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Android Package (*.apk)|*.apk";
                ofd.InitialDirectory = _currentLocalPath;
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    await InstallApkFileAsync(dev.Serial, ofd.FileName);
                }
            }
        }

        private async Task InstallSelectedApkAsync()
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device") return;
            foreach (ListViewItem item in GetTargetItems(_localList))
            {
                FileInfo fi = item.Tag as FileInfo;
                if (fi != null && fi.Extension.Equals(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    await InstallApkFileAsync(dev.Serial, fi.FullName);
                }
            }
        }

        private async Task InstallApkFileAsync(string serial, string apkPath)
        {
            _cts = new CancellationTokenSource();
            SetTransferUi(true);
            StartProgressTracking("Installing " + Path.GetFileName(apkPath) + "...", new FileInfo(apkPath).Length, false, "", serial, "");
            Log("Installing APK: " + apkPath);
            try
            {
                AdbResult res = await _adb.InstallApkAsync(serial, apkPath, HandleAdbOutputLine, _cts.Token);
                FinishProgressTracking(res.ExitCode == 0, new FileInfo(apkPath).Length);
            }
            catch (OperationCanceledException)
            {
                FinishProgressTracking(false, 0);
                Log("APK install cancelled.");
            }
            finally { SetTransferUi(false); }
        }

        private List<ListViewItem> GetTargetItems(ListView lv)
        {
            List<ListViewItem> items = new List<ListViewItem>();
            foreach (ListViewItem item in lv.CheckedItems) items.Add(item);
            if (items.Count == 0)
            {
                foreach (ListViewItem item in lv.SelectedItems) items.Add(item);
            }
            return items;
        }

        private async Task DeleteRemoteSelectedAsync()
        {
            AdbDevice dev = SelectedDevice();
            List<ListViewItem> targets = GetTargetItems(_remoteList);
            if (dev == null || dev.State != "device" || targets.Count == 0) return;
            DialogResult confirm = MessageBox.Show(
                string.Format("Delete {0} item(s) from your phone? This cannot be undone.", targets.Count),
                "Confirm Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            foreach (ListViewItem item in targets)
            {
                RemoteEntry entry = item.Tag as RemoteEntry;
                if (entry != null)
                {
                    await _adb.DeleteAsync(dev.Serial, entry.FullPath, CancellationToken.None);
                    Log("Deleted: " + entry.FullPath);
                }
            }
            await LoadRemoteDirectoryAsync(_currentRemotePath);
            await UpdateStorageInfoAsync();
        }

        private async Task PushSelectedAsync()
        {
            List<ListViewItem> targets = GetTargetItems(_localList);
            if (targets.Count == 0)
            {
                Log("Check or select file(s)/folder(s) on the PC side first.");
                return;
            }
            List<string> paths = new List<string>();
            foreach (ListViewItem item in targets)
            {
                FileSystemInfo fsi = item.Tag as FileSystemInfo;
                if (fsi != null) paths.Add(fsi.FullName);
            }
            await PushPathsAsync(paths.ToArray());
        }

        private async Task PushPathsAsync(string[] localPaths)
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device")
            {
                Log("Connect your phone with USB Debugging first.");
                return;
            }

            _cts = new CancellationTokenSource();
            SetTransferUi(true);
            bool allOk = true;
            long totalDone = 0;

            try
            {
                foreach (string local in localPaths)
                {
                    long sz = GetLocalPathSize(local);
                    string remoteTarget = _currentRemotePath.TrimEnd('/') + "/" + Path.GetFileName(local);
                    StartProgressTracking("Sending " + Path.GetFileName(local) + "...", sz, false, "", dev.Serial, remoteTarget);
                    Log("Sending " + local + " -> " + _currentRemotePath);
                    AdbResult res = await _adb.PushAsync(dev.Serial, local, _currentRemotePath, HandleAdbOutputLine, _cts.Token);
                    if (res.ExitCode != 0)
                    {
                        allOk = false;
                        Log("Send failed (exit " + res.ExitCode + ")");
                    }
                    else
                    {
                        totalDone += sz;
                    }
                }
                FinishProgressTracking(allOk, totalDone);
                await LoadRemoteDirectoryAsync(_currentRemotePath);
                await UpdateStorageInfoAsync();
            }
            catch (OperationCanceledException)
            {
                FinishProgressTracking(false, totalDone);
                Log("Transfer cancelled.");
            }
            finally
            {
                SetTransferUi(false);
            }
        }

        private async Task PullSelectedAsync()
        {
            AdbDevice dev = SelectedDevice();
            if (dev == null || dev.State != "device")
            {
                Log("Connect your phone with USB Debugging first.");
                return;
            }
            List<ListViewItem> targets = GetTargetItems(_remoteList);
            if (targets.Count == 0)
            {
                Log("Check or select file(s)/folder(s) on the Phone side first.");
                return;
            }

            _cts = new CancellationTokenSource();
            SetTransferUi(true);
            bool allOk = true;
            long totalDone = 0;

            try
            {
                foreach (ListViewItem item in targets)
                {
                    RemoteEntry entry = item.Tag as RemoteEntry;
                    if (entry == null) continue;

                    long expectedBytes = entry.IsDirectory
                        ? await _adb.GetRemoteSizeBytesAsync(dev.Serial, entry.FullPath, _cts.Token)
                        : entry.Size;

                    AdbResult res;
                    if (entry.IsDirectory && _turboTarCheck.Checked)
                    {
                        string tarDest = Path.Combine(_currentLocalPath, entry.Name + ".tar");
                        StartProgressTracking("Copying " + entry.Name + ".tar...", expectedBytes, true, tarDest, dev.Serial, entry.FullPath);
                        res = await _adb.TurboPullFolderAsync(dev.Serial, entry.FullPath, _currentLocalPath, HandleAdbOutputLine, _cts.Token);
                        totalDone += GetLocalPathSize(tarDest);
                    }
                    else
                    {
                        string dest = Path.Combine(_currentLocalPath, entry.Name);
                        StartProgressTracking("Copying " + entry.Name + "...", expectedBytes, true, dest, dev.Serial, entry.FullPath);
                        Log("Copying " + entry.FullPath + " -> " + dest);
                        res = await _adb.PullAsync(dev.Serial, entry.FullPath, dest, HandleAdbOutputLine, _cts.Token);
                        totalDone += GetLocalPathSize(dest);
                    }

                    if (res.ExitCode != 0)
                    {
                        allOk = false;
                        Log("Copy failed (exit " + res.ExitCode + ")");
                    }
                }
                FinishProgressTracking(allOk, totalDone);
                LoadLocalDirectory(_currentLocalPath);
            }
            catch (OperationCanceledException)
            {
                FinishProgressTracking(false, totalDone);
                Log("Transfer cancelled.");
            }
            finally
            {
                SetTransferUi(false);
            }
        }

        private static long GetLocalPathSize(string path)
        {
            try
            {
                if (File.Exists(path)) return new FileInfo(path).Length;
                if (Directory.Exists(path))
                {
                    long sum = 0;
                    foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                    {
                        try { sum += new FileInfo(f).Length; } catch { }
                    }
                    return sum;
                }
            }
            catch { }
            return 0;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return string.Format("{0:F1} KB", kb);
            double mb = kb / 1024.0;
            if (mb < 1024) return string.Format("{0:F1} MB", mb);
            return string.Format("{0:F2} GB", mb / 1024.0);
        }

        private static string PromptInput(string title, string prompt, string defaultValue, bool dark)
        {
            using (Form dlg = new Form())
            {
                dlg.Text = title;
                dlg.Size = new Size(400, 158);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                if (dark)
                {
                    dlg.BackColor = Color.FromArgb(30, 33, 42);
                    dlg.ForeColor = Color.FromArgb(234, 237, 243);
                }

                Label lbl = new Label { Text = prompt, Left = 14, Top = 14, Width = 360 };
                TextBox tb = new TextBox { Text = defaultValue, Left = 14, Top = 40, Width = 356 };
                Button ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 210, Top = 76, Width = 75 };
                Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 295, Top = 76, Width = 75 };
                if (dark)
                {
                    tb.BackColor = Color.FromArgb(44, 48, 58);
                    tb.ForeColor = Color.White;
                    ok.FlatStyle = FlatStyle.Flat;
                    ok.BackColor = Color.FromArgb(0, 120, 212);
                    ok.ForeColor = Color.White;
                    cancel.FlatStyle = FlatStyle.Flat;
                    cancel.BackColor = Color.FromArgb(48, 53, 64);
                    cancel.ForeColor = Color.White;
                }
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                dlg.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });

                return dlg.ShowDialog() == DialogResult.OK ? tb.Text : null;
            }
        }
    }
}
