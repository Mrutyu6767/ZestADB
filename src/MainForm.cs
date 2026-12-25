using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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

    public class RoundedPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color BorderColor { get; set; }

        public RoundedPanel()
        {
            CornerRadius = 16;
            BorderColor = Color.Transparent;
            DoubleBuffered = true;
            Resize += delegate { Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color outerBg = Parent != null ? Parent.BackColor : BackColor;
            using (SolidBrush clearBr = new SolidBrush(outerBg))
            {
                e.Graphics.FillRectangle(clearBr, ClientRectangle);
            }
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = CreateRoundRect(rect, CornerRadius))
            {
                using (SolidBrush fillBr = new SolidBrush(BackColor))
                {
                    e.Graphics.FillPath(fillBr, path);
                }
                if (BorderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(BorderColor, 1f))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            }
        }

        public static GraphicsPath CreateRoundRect(Rectangle rect, int radius)
        {
            int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            if (d < 2) d = 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class PillButton : Button
    {
        public int CornerRadius { get; set; }
        public Color NormalColor { get; set; }
        public Color HoverColor { get; set; }
        public Color OutlineColor { get; set; }
        private bool _hovering = false;

        public PillButton()
        {
            CornerRadius = 15;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            MouseEnter += delegate { _hovering = true; Invalidate(); };
            MouseLeave += delegate { _hovering = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color parentBg = Parent != null ? Parent.BackColor : BackColor;
            using (SolidBrush clearBr = new SolidBrush(parentBg))
            {
                e.Graphics.FillRectangle(clearBr, ClientRectangle);
            }

            Color fill = Enabled
                ? (_hovering ? HoverColor : NormalColor)
                : Color.FromArgb(120, NormalColor.R, NormalColor.G, NormalColor.B);

            Rectangle rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using (GraphicsPath path = RoundedPanel.CreateRoundRect(rect, CornerRadius))
            using (SolidBrush fillBr = new SolidBrush(fill))
            {
                e.Graphics.FillPath(fillBr, path);
                if (OutlineColor != Color.Transparent)
                {
                    using (Pen p = new Pen(OutlineColor, 1f))
                    {
                        e.Graphics.DrawPath(p, path);
                    }
                }
            }

            Color txtColor = Enabled ? ForeColor : Color.FromArgb(150, ForeColor.R, ForeColor.G, ForeColor.B);
            TextRenderer.DrawText(e.Graphics, Text, Font, rect, txtColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    public class ExpressiveProgressBar : Control
    {
        private int _value = 0;
        private bool _indeterminate = false;
        private int _marqueePos = 0;
        private System.Windows.Forms.Timer _animTimer;

        public Color TrackColor { get; set; }
        public Color FillColor { get; set; }

        public int Value
        {
            get { return _value; }
            set { _value = Math.Max(0, Math.Min(100, value)); Invalidate(); }
        }

        public bool IsIndeterminate
        {
            get { return _indeterminate; }
            set
            {
                _indeterminate = value;
                if (_indeterminate) _animTimer.Start();
                else _animTimer.Stop();
                Invalidate();
            }
        }

        public ExpressiveProgressBar()
        {
            DoubleBuffered = true;
            TrackColor = Color.FromArgb(46, 50, 62);
            FillColor = Color.FromArgb(138, 180, 248);
            _animTimer = new System.Windows.Forms.Timer { Interval = 25 };
            _animTimer.Tick += delegate
            {
                _marqueePos = (_marqueePos + 6) % Math.Max(1, Width + 120);
                Invalidate();
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle trackRect = new Rectangle(0, 2, Width - 1, Height - 5);
            int radius = Math.Max(4, trackRect.Height / 2);

            using (GraphicsPath trackPath = RoundedPanel.CreateRoundRect(trackRect, radius))
            using (SolidBrush trackBr = new SolidBrush(TrackColor))
            {
                e.Graphics.FillPath(trackBr, trackPath);
                e.Graphics.SetClip(trackPath);

                if (_indeterminate)
                {
                    int segW = Math.Max(60, Width / 4);
                    int x = _marqueePos - segW;
                    Rectangle segRect = new Rectangle(x, trackRect.Y, segW, trackRect.Height);
                    using (GraphicsPath segPath = RoundedPanel.CreateRoundRect(segRect, radius))
                    using (SolidBrush fillBr = new SolidBrush(FillColor))
                    {
                        e.Graphics.FillPath(fillBr, segPath);
                    }
                }
                else if (_value > 0)
                {
                    int fillW = Math.Max(trackRect.Height, (int)(trackRect.Width * (_value / 100.0)));
                    Rectangle fillRect = new Rectangle(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                    using (GraphicsPath fillPath = RoundedPanel.CreateRoundRect(fillRect, radius))
                    using (SolidBrush fillBr = new SolidBrush(FillColor))
                    {
                        e.Graphics.FillPath(fillBr, fillPath);
                    }
                }
                e.Graphics.ResetClip();
            }
        }
    }

    public class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);

        public const string AppVersion = "3.3.0";

        private readonly AdbClient _adb = new AdbClient();
        private CancellationTokenSource _cts;
        private bool _isDarkMode = true;
        private bool _logVisible = true;

        private RoundedPanel _topPanel;
        private Panel _bottomPanel;
        private RoundedPanel _bottomCard;
        private RoundedPanel _localCard;
        private RoundedPanel _remoteCard;
        private Panel _localHeader;
        private Panel _remoteHeader;
        private SplitContainer _split;

        private Label _devLbl;
        private Label _localTitle;
        private Label _remoteTitle;
        private Label _storageLabel;
        private Label _brandLabel;
        private Label _localFilterLbl;
        private Label _remoteFilterLbl;

        private ComboBox _deviceCombo;
        private PillButton _refreshDevicesBtn;
        private PillButton _wirelessBtn;
        private PillButton _installApkBtn;
        private PillButton _toolsBtn;
        private PillButton _themeBtn;
        private Label _statusBadge;

        private TextBox _localPathBox;
        private TextBox _localFilterBox;
        private PillButton _localUpBtn;
        private PillButton _localBrowseBtn;
        private CheckBox _localSelectAll;
        private Label _localCountLabel;
        private DoubleBufferedListView _localList;

        private TextBox _remotePathBox;
        private TextBox _remoteFilterBox;
        private PillButton _remoteUpBtn;
        private PillButton _remoteRefreshBtn;
        private PillButton _remoteNewFolderBtn;
        private PillButton _remoteRenameBtn;
        private PillButton _remoteDeleteBtn;
        private ComboBox _remoteQuickNav;
        private CheckBox _remoteSelectAll;
        private Label _remoteCountLabel;
        private DoubleBufferedListView _remoteList;

        private PillButton _pushBtn;
        private PillButton _pullBtn;
        private CheckBox _turboTarCheck;
        private PillButton _cancelBtn;
        private PillButton _toggleLogBtn;
        private ExpressiveProgressBar _progressBar;
        private Label _progressLabel;
        private Label _speedLabel;
        private TextBox _logBox;

        private string _currentLocalPath;
        private string _currentRemotePath = "/sdcard";
        private bool _suppressCheckEvents = false;
        private readonly List<FileSystemInfo> _allLocalEntries = new List<FileSystemInfo>();
        private readonly List<RemoteEntry> _allRemoteEntries = new List<RemoteEntry>();

        // Live transfer tracking (generation-guarded to prevent async race)
        private System.Windows.Forms.Timer _progressTimer;
        private Stopwatch _transferWatch = new Stopwatch();
        private bool _transferActive = false;
        private int _transferGeneration = 0;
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

        private ImageList _iconList;

        public MainForm()
        {
            BuildIconList();
            InitializeUi();
            ApplyTheme(_isDarkMode);
            _currentLocalPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            LoadLocalDirectory(_currentLocalPath);
            Shown += async delegate { await RefreshDevicesAsync(); };
        }

        private void BuildIconList()
        {
            _iconList = new ImageList();
            _iconList.ImageSize = new Size(18, 18);
            _iconList.ColorDepth = ColorDepth.Depth32Bit;
            _iconList.Images.Add(DrawFolderIcon(Color.FromArgb(245, 185, 66), Color.FromArgb(215, 148, 35)));
            _iconList.Images.Add(DrawFileIcon(Color.FromArgb(160, 170, 190)));
            _iconList.Images.Add(DrawFileIcon(Color.FromArgb(61, 220, 132)));
            _iconList.Images.Add(DrawFileIcon(Color.FromArgb(100, 160, 248)));
        }

        private static Bitmap DrawFolderIcon(Color mainColor, Color tabColor)
        {
            Bitmap bmp = new Bitmap(18, 18);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush tabBr = new SolidBrush(tabColor))
                using (GraphicsPath tabPath = RoundedPanel.CreateRoundRect(new Rectangle(1, 2, 8, 5), 2))
                {
                    g.FillPath(tabBr, tabPath);
                }
                using (SolidBrush bodyBr = new SolidBrush(mainColor))
                using (GraphicsPath bodyPath = RoundedPanel.CreateRoundRect(new Rectangle(1, 5, 15, 10), 2))
                {
                    g.FillPath(bodyBr, bodyPath);
                }
            }
            return bmp;
        }

        private static Bitmap DrawFileIcon(Color badgeColor)
        {
            Bitmap bmp = new Bitmap(18, 18);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush docBr = new SolidBrush(Color.FromArgb(225, 230, 240)))
                using (GraphicsPath docPath = RoundedPanel.CreateRoundRect(new Rectangle(3, 1, 12, 15), 2))
                {
                    g.FillPath(docBr, docPath);
                }
                using (SolidBrush barBr = new SolidBrush(badgeColor))
                {
                    g.FillRectangle(barBr, 5, 10, 8, 3);
                }
            }
            return bmp;
        }

        private static int GetFileIconIndex(string name)
        {
            string ext = Path.GetExtension(name ?? "").ToLowerInvariant();
            if (ext == ".apk") return 2;
            if (ext == ".zip" || ext == ".tar" || ext == ".zst" || ext == ".img" || ext == ".7z" || ext == ".rar") return 3;
            return 1;
        }

        private void InitializeUi()
        {
            Text = "ZestADB v" + AppVersion + " — By-Mrutyu";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = new Size(1240, 800);
            MinimumSize = new Size(1000, 640);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            Padding = new Padding(12);

            // Top Material 3 Expressive Card
            _topPanel = new RoundedPanel { Dock = DockStyle.Top, Height = 58, CornerRadius = 16, Padding = new Padding(14, 10, 14, 10) };
            _devLbl = new Label { Text = "Device", AutoSize = true, Location = new Point(16, 19), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            _deviceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(74, 15), Width = 230 };
            _deviceCombo.SelectedIndexChanged += async delegate
            {
                await LoadRemoteDirectoryAsync(_currentRemotePath);
                await UpdateStorageInfoAsync();
            };

            _refreshDevicesBtn = CreateTonalPill("Refresh", 312, 13, 76);
            _refreshDevicesBtn.Click += async delegate { await RefreshDevicesAsync(); };

            _wirelessBtn = CreateTonalPill("Wi-Fi ADB", 394, 13, 88);
            _wirelessBtn.Click += async delegate { await ConnectWirelessAsync(); };

            _installApkBtn = CreateTonalPill("Install APK", 488, 13, 94);
            _installApkBtn.Click += async delegate { await InstallApkDialogAsync(); };

            _toolsBtn = CreateTonalPill("Tools ▾", 588, 13, 84);
            _toolsBtn.Click += delegate { ShowToolsMenu(); };

            _statusBadge = new Label
            {
                Text = "Checking...",
                AutoSize = true,
                Location = new Point(682, 19),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };

            _storageLabel = new Label
            {
                Text = "",
                AutoSize = false,
                Width = 200,
                Height = 22,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(850, 18),
                Font = new Font("Segoe UI", 9f)
            };

            _themeBtn = CreateTonalPill("Light Mode", 1086, 13, 104);
            _themeBtn.Click += delegate
            {
                _isDarkMode = !_isDarkMode;
                ApplyTheme(_isDarkMode);
            };

            _topPanel.Layout += delegate
            {
                int w = _topPanel.ClientSize.Width;
                _themeBtn.Left = w - _themeBtn.Width - 14;
                _storageLabel.Left = Math.Max(_statusBadge.Right + 10, _themeBtn.Left - _storageLabel.Width - 10);
            };

            _topPanel.Controls.AddRange(new Control[]
            {
                _devLbl, _deviceCombo, _refreshDevicesBtn, _wirelessBtn, _installApkBtn, _toolsBtn,
                _statusBadge, _storageLabel, _themeBtn
            });

            // Bottom Expressive Card (Actions + Progress + Log)
            _bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 232, Padding = new Padding(0, 10, 0, 0) };
            _bottomCard = new RoundedPanel { Dock = DockStyle.Fill, CornerRadius = 16, Padding = new Padding(14, 10, 14, 12) };

            Panel actionBar = new Panel { Dock = DockStyle.Top, Height = 44 };
            _pushBtn = CreateExpressivePill("Send to Phone ->", 0, 4, 160, 34);
            _pushBtn.Click += async delegate { await PushSelectedAsync(); };

            _pullBtn = CreateExpressivePill("<- Copy to PC", 168, 4, 154, 34);
            _pullBtn.Click += async delegate { await PullSelectedAsync(); };

            _turboTarCheck = new CheckBox
            {
                Text = "Fast Folder Mode (.tar for small files)",
                AutoSize = true,
                Location = new Point(338, 11)
            };

            _cancelBtn = CreateTonalPill("Cancel", 620, 6, 82);
            _cancelBtn.Enabled = false;
            _cancelBtn.Click += delegate { if (_cts != null) _cts.Cancel(); };

            _toggleLogBtn = CreateTonalPill("Hide Log", 974, 6, 88);
            _toggleLogBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _toggleLogBtn.Click += delegate { ToggleLogPanel(); };

            _brandLabel = new Label
            {
                Text = "By-Mrutyu",
                AutoSize = false,
                Width = 100,
                Height = 28,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(1068, 7),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };

            actionBar.Controls.AddRange(new Control[] { _pushBtn, _pullBtn, _turboTarCheck, _cancelBtn, _toggleLogBtn, _brandLabel });

            Panel progressPanel = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(0, 2, 0, 6) };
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

            _progressBar = new ExpressiveProgressBar { Dock = DockStyle.Fill };
            progressPanel.Controls.Add(_progressBar);
            progressPanel.Controls.Add(progressTextRow);

            _logBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BorderStyle = BorderStyle.None
            };

            _bottomCard.Controls.Add(_logBox);
            _bottomCard.Controls.Add(progressPanel);
            _bottomCard.Controls.Add(actionBar);
            _bottomPanel.Controls.Add(_bottomCard);

            // Split container for PC & Phone Cards
            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 10,
                Padding = new Padding(0, 10, 0, 0)
            };
            Load += delegate { _split.SplitterDistance = _split.Width / 2; };

            // Left: PC Card
            _localCard = new RoundedPanel { Dock = DockStyle.Fill, CornerRadius = 16, Padding = new Padding(12, 10, 12, 12) };
            _localHeader = new Panel { Dock = DockStyle.Top, Height = 96 };
            _localTitle = new Label { Text = "Your Computer (PC)", AutoSize = true, Location = new Point(2, 4), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            _localSelectAll = new CheckBox { Text = "Select All", AutoSize = true, Location = new Point(170, 6) };
            _localSelectAll.CheckedChanged += delegate { ToggleAllChecked(_localList, _localSelectAll.Checked); };
            _localCountLabel = new Label { Text = "0 checked", AutoSize = true, Location = new Point(260, 7) };

            _localUpBtn = CreateTonalPill("Up", 2, 32, 48);
            _localUpBtn.Click += delegate { NavigateLocalUp(); };
            _localPathBox = new TextBox { Location = new Point(56, 35), Width = 406, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _localPathBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; LoadLocalDirectory(_localPathBox.Text.Trim()); }
            };
            _localBrowseBtn = CreateTonalPill("Browse", 468, 32, 78);
            _localBrowseBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _localBrowseBtn.Click += delegate { BrowseLocalFolder(); };

            _localFilterLbl = new Label { Text = "Filter:", AutoSize = true, Location = new Point(2, 68) };
            _localFilterBox = new TextBox { Location = new Point(56, 65), Width = 490, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _localFilterBox.TextChanged += delegate { RenderLocalEntries(); };

            _localHeader.Controls.AddRange(new Control[]
            {
                _localTitle, _localSelectAll, _localCountLabel,
                _localUpBtn, _localPathBox, _localBrowseBtn,
                _localFilterLbl, _localFilterBox
            });

            _localList = CreateFileListView("Name (double-click folder to open)", _iconList);
            _localList.DoubleClick += delegate { OpenSelectedLocal(); };
            _localList.ItemChecked += delegate { UpdateSelectionCount(_localList, _localCountLabel); };
            _localList.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Back) NavigateLocalUp();
                else if (e.KeyCode == Keys.F5) LoadLocalDirectory(_currentLocalPath);
                else if (e.KeyCode == Keys.Enter) OpenSelectedLocal();
            };
            _localList.ContextMenuStrip = BuildLocalContextMenu();

            _localCard.Controls.Add(_localList);
            _localCard.Controls.Add(_localHeader);
            _split.Panel1.Controls.Add(_localCard);

            // Right: Phone Card
            _remoteCard = new RoundedPanel { Dock = DockStyle.Fill, CornerRadius = 16, Padding = new Padding(12, 10, 12, 12) };
            _remoteHeader = new Panel { Dock = DockStyle.Top, Height = 96 };
            _remoteTitle = new Label { Text = "Android Phone (Drop files here)", AutoSize = true, Location = new Point(2, 4), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            _remoteSelectAll = new CheckBox { Text = "Select All", AutoSize = true, Location = new Point(236, 6) };
            _remoteSelectAll.CheckedChanged += delegate { ToggleAllChecked(_remoteList, _remoteSelectAll.Checked); };
            _remoteCountLabel = new Label { Text = "0 checked", AutoSize = true, Location = new Point(324, 7) };

            _remoteQuickNav = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(406, 3), Width = 142, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _remoteQuickNav.Items.AddRange(new object[] { "Quick Jump...", "Internal Storage (/sdcard)", "Downloads", "Camera (DCIM)", "Documents" });
            _remoteQuickNav.SelectedIndex = 0;
            _remoteQuickNav.SelectedIndexChanged += async delegate { await HandleQuickNavAsync(); };

            _remoteUpBtn = CreateTonalPill("Up", 2, 32, 46);
            _remoteUpBtn.Click += async delegate { await NavigateRemoteUpAsync(); };
            _remotePathBox = new TextBox { Text = _currentRemotePath, Location = new Point(54, 35), Width = 216, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _remotePathBox.KeyDown += async delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await LoadRemoteDirectoryAsync(_remotePathBox.Text.Trim()); }
            };
            _remoteNewFolderBtn = CreateTonalPill("+ Folder", 276, 32, 72);
            _remoteNewFolderBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteNewFolderBtn.Click += async delegate { await CreateRemoteFolderAsync(); };

            _remoteRenameBtn = CreateTonalPill("Rename", 352, 32, 68);
            _remoteRenameBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteRenameBtn.Click += async delegate { await RenameRemoteSelectedAsync(); };

            _remoteDeleteBtn = CreateTonalPill("Delete", 424, 32, 60);
            _remoteDeleteBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteDeleteBtn.Click += async delegate { await DeleteRemoteSelectedAsync(); };

            _remoteRefreshBtn = CreateTonalPill("Reload", 488, 32, 60);
            _remoteRefreshBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _remoteRefreshBtn.Click += async delegate { await LoadRemoteDirectoryAsync(_currentRemotePath); };

            _remoteFilterLbl = new Label { Text = "Filter:", AutoSize = true, Location = new Point(2, 68) };
            _remoteFilterBox = new TextBox { Location = new Point(54, 65), Width = 494, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            _remoteFilterBox.TextChanged += delegate { RenderRemoteEntries(); };

            _remoteHeader.Controls.AddRange(new Control[]
            {
                _remoteTitle, _remoteSelectAll, _remoteCountLabel, _remoteQuickNav,
                _remoteUpBtn, _remotePathBox, _remoteNewFolderBtn, _remoteRenameBtn, _remoteDeleteBtn, _remoteRefreshBtn,
                _remoteFilterLbl, _remoteFilterBox
            });

            _remoteList = CreateFileListView("Name (double-click folder to open)", _iconList);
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

            _remoteCard.Controls.Add(_remoteList);
            _remoteCard.Controls.Add(_remoteHeader);
            _split.Panel2.Controls.Add(_remoteCard);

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
            _bottomPanel.Height = _logVisible ? 232 : 120;
            _toggleLogBtn.Text = _logVisible ? "Hide Log" : "Show Log";
        }

        private static PillButton CreateTonalPill(string text, int x, int y, int width)
        {
            return new PillButton
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, 30),
                CornerRadius = 15,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular)
            };
        }

        private static PillButton CreateExpressivePill(string text, int x, int y, int width, int height)
        {
            return new PillButton
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                CornerRadius = height / 2,
                OutlineColor = Color.Transparent,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
        }

        private static DoubleBufferedListView CreateFileListView(string firstColTitle, ImageList icons)
        {
            DoubleBufferedListView lv = new DoubleBufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = true,
                BorderStyle = BorderStyle.None,
                SmallImageList = icons
            };
            lv.Columns.Add(firstColTitle, 300);
            lv.Columns.Add("Size", 95, HorizontalAlignment.Right);
            lv.Columns.Add("Modified", 135);
            return lv;
        }

        private void ApplyTheme(bool dark)
        {
            Color surface = dark ? Color.FromArgb(15, 17, 23) : Color.FromArgb(238, 242, 247);
            Color surfaceCard = dark ? Color.FromArgb(23, 26, 35) : Color.White;
            Color listBg = dark ? Color.FromArgb(18, 21, 29) : Color.FromArgb(248, 250, 252);
            Color inputBg = dark ? Color.FromArgb(30, 35, 48) : Color.FromArgb(241, 245, 249);
            Color cardBorder = dark ? Color.FromArgb(42, 49, 66) : Color.FromArgb(214, 223, 236);

            Color tonalBg = dark ? Color.FromArgb(33, 38, 52) : Color.FromArgb(230, 236, 245);
            Color tonalHover = dark ? Color.FromArgb(44, 51, 70) : Color.FromArgb(216, 226, 240);
            Color tonalBorder = dark ? Color.FromArgb(53, 61, 84) : Color.FromArgb(196, 208, 226);

            Color pushBg = dark ? Color.FromArgb(59, 130, 246) : Color.FromArgb(37, 99, 235);
            Color pushHover = dark ? Color.FromArgb(84, 148, 250) : Color.FromArgb(29, 78, 216);
            Color pullBg = dark ? Color.FromArgb(16, 185, 129) : Color.FromArgb(5, 150, 105);
            Color pullHover = dark ? Color.FromArgb(36, 202, 146) : Color.FromArgb(4, 120, 87);

            Color textFg = dark ? Color.FromArgb(229, 233, 240) : Color.FromArgb(30, 41, 59);
            Color mutedFg = dark ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139);
            Color accentFg = dark ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235);

            try
            {
                int val = dark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref val, sizeof(int));
                uint cap = (uint)ColorTranslator.ToWin32(surface);
                uint txt = (uint)ColorTranslator.ToWin32(textFg);
                DwmSetWindowAttribute(Handle, 35, ref cap, sizeof(uint));
                DwmSetWindowAttribute(Handle, 36, ref txt, sizeof(uint));
            }
            catch { }

            BackColor = surface;
            ForeColor = textFg;
            _bottomPanel.BackColor = surface;
            _split.BackColor = surface;

            foreach (RoundedPanel card in new[] { _topPanel, _bottomCard, _localCard, _remoteCard })
            {
                card.BackColor = surfaceCard;
                card.BorderColor = cardBorder;
                card.Invalidate();
            }
            _localHeader.BackColor = surfaceCard;
            _remoteHeader.BackColor = surfaceCard;

            foreach (Control lbl in new Control[]
            {
                _devLbl, _statusBadge, _storageLabel, _localTitle, _remoteTitle,
                _localSelectAll, _remoteSelectAll, _turboTarCheck,
                _localCountLabel, _remoteCountLabel, _localFilterLbl, _remoteFilterLbl,
                _brandLabel, _progressLabel, _speedLabel
            })
            {
                lbl.BackColor = Color.Transparent;
            }

            _devLbl.ForeColor = textFg;
            _localTitle.ForeColor = textFg;
            _remoteTitle.ForeColor = textFg;
            _localSelectAll.ForeColor = textFg;
            _remoteSelectAll.ForeColor = textFg;
            _turboTarCheck.ForeColor = textFg;
            _localCountLabel.ForeColor = mutedFg;
            _remoteCountLabel.ForeColor = mutedFg;
            _localFilterLbl.ForeColor = mutedFg;
            _remoteFilterLbl.ForeColor = mutedFg;
            _storageLabel.ForeColor = mutedFg;
            _brandLabel.ForeColor = accentFg;
            _progressLabel.ForeColor = textFg;
            _speedLabel.ForeColor = accentFg;

            _progressBar.TrackColor = dark ? Color.FromArgb(38, 44, 60) : Color.FromArgb(220, 228, 240);
            _progressBar.FillColor = accentFg;
            _progressBar.Invalidate();

            _localList.BackColor = listBg;
            _localList.ForeColor = textFg;
            _remoteList.BackColor = listBg;
            _remoteList.ForeColor = textFg;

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

            _pushBtn.NormalColor = pushBg;
            _pushBtn.HoverColor = pushHover;
            _pushBtn.ForeColor = Color.White;
            _pushBtn.Invalidate();
            _pullBtn.NormalColor = pullBg;
            _pullBtn.HoverColor = pullHover;
            _pullBtn.ForeColor = Color.White;
            _pullBtn.Invalidate();

            foreach (PillButton btn in new[]
            {
                _refreshDevicesBtn, _wirelessBtn, _installApkBtn, _toolsBtn, _themeBtn,
                _localUpBtn, _localBrowseBtn,
                _remoteUpBtn, _remoteNewFolderBtn, _remoteRenameBtn, _remoteDeleteBtn, _remoteRefreshBtn,
                _cancelBtn, _toggleLogBtn
            })
            {
                btn.NormalColor = tonalBg;
                btn.HoverColor = tonalHover;
                btn.OutlineColor = tonalBorder;
                btn.ForeColor = textFg;
                btn.Invalidate();
            }

            _logBox.BackColor = dark ? Color.FromArgb(12, 14, 20) : Color.FromArgb(241, 245, 249);
            _logBox.ForeColor = dark ? Color.FromArgb(203, 213, 225) : Color.FromArgb(30, 41, 59);
            _themeBtn.Text = dark ? "Light Mode" : "Dark Mode";
        }

        private static bool IsAdbShellReady(AdbDevice dev)
        {
            return dev != null && (dev.State == "device" || dev.State == "recovery");
        }

        private void ShowToolsMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("ADB Logcat & Crash Catcher", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (!IsAdbShellReady(dev)) { Log("Connect your phone in Android or Recovery mode first."); return; }
                new LogcatForm(_adb, dev.Serial, _isDarkMode).Show(this);
            });
            menu.Items.Add("Scrcpy Control Center", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (!IsAdbShellReady(dev)) { Log("Connect your phone in Android or Recovery mode first."); return; }
                if (dev.State == "recovery")
                    new RecoveryMirrorForm(_adb, dev.Serial, _isDarkMode).Show(this);
                else
                    new ScrcpyForm(dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("App & Debloat Manager", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "device") { Log("App Manager requires Android OS (USB Debugging)."); return; }
                new AppManagerForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("Screenshot & Screen Recorder", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "device") { Log("Screenshot/Record requires Android OS."); return; }
                new ScreenCaptureForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("Device Info, Props & Reboot", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (!IsAdbShellReady(dev)) { Log("Connect your phone in Android or Recovery mode first."); return; }
                new DeviceInfoRebootForm(_adb, dev.Serial, _isDarkMode).Show(this);
            });
            menu.Items.Add("Root Partition Backup (boot / dtbo)", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (!IsAdbShellReady(dev)) { Log("Connect your phone in Android or Recovery mode first."); return; }
                new PartitionBackupForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("Smart Media Backup (Skip Existing)", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (!IsAdbShellReady(dev)) { Log("Connect your phone in Android or Recovery mode first."); return; }
                new SmartBackupForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("TWRP Control Panel (Full)", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "recovery") { Log("Connect your phone in TWRP Recovery mode first."); return; }
                new TwrpControlForm(_adb, dev.Serial, _isDarkMode).Show(this);
            });
            menu.Items.Add("ADB Sideload (.zip ROM / Module)", null, async delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "sideload")
                {
                    Log("Put your phone into Recovery -> Apply update -> Apply from ADB (sideload mode) first.");
                    return;
                }
                using (OpenFileDialog ofd = new OpenFileDialog { Title = "Select ZIP to Sideload", Filter = "ZIP Packages (*.zip)|*.zip|All Files|*.*" })
                {
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    _cts = new CancellationTokenSource();
                    SetTransferUi(true);
                    try
                    {
                        StartProgressTracking("Sideloading " + Path.GetFileName(ofd.FileName) + "...", new FileInfo(ofd.FileName).Length, false, "", dev.Serial, "");
                        Log("Sideloading: " + ofd.FileName);
                        AdbResult res = await _adb.RunAsync(string.Format("-s \"{0}\" sideload \"{1}\"", dev.Serial, ofd.FileName), HandleAdbOutputLine, _cts.Token);
                        FinishProgressTracking(res.ExitCode == 0, new FileInfo(ofd.FileName).Length);
                    }
                    finally { SetTransferUi(false); }
                }
            });
            menu.Items.Add("Open URL / Send Text to Phone", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "device") { Log("Connect your phone with USB Debugging first."); return; }
                new QuickSendTextForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("Split APK / .apks / .xapk Installer", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "device") { Log("Connect your phone with USB Debugging first."); return; }
                new SplitApkInstallerForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("Magisk / KernelSU Module Manager", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (!IsAdbShellReady(dev)) { Log("Connect your phone in Android or Recovery mode first."); return; }
                new ModuleManagerForm(_adb, dev.Serial, _isDarkMode).ShowDialog(this);
            });
            menu.Items.Add("Battery & Charging Monitor", null, delegate
            {
                AdbDevice dev = SelectedDevice();
                if (dev == null || dev.State != "device") { Log("Connect your phone with USB Debugging first."); return; }
                new BatteryMonitorForm(_adb, dev.Serial, _isDarkMode).Show(this);
            });
            menu.Items.Add(new ToolStripSeparator());
            bool reg = ExplorerContextMenuHelper.IsRegistered();
            ToolStripMenuItem ctxItem = new ToolStripMenuItem("Right-Click \"Send to Phone\" in Windows Explorer") { Checked = reg };
            ctxItem.Click += delegate
            {
                if (ExplorerContextMenuHelper.IsRegistered())
                {
                    ExplorerContextMenuHelper.Unregister();
                    Log("Removed Windows Explorer \"Send to Phone\" context menu.");
                }
                else
                {
                    ExplorerContextMenuHelper.Register();
                    Log("Added Windows Explorer \"Send to Phone (ZestADB)\" right-click menu.");
                }
            };
            menu.Items.Add(ctxItem);
            menu.Show(_toolsBtn, new Point(0, _toolsBtn.Height + 4));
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
            _pushBtn.Invalidate();
            _pullBtn.Invalidate();
            _installApkBtn.Invalidate();
            _cancelBtn.Invalidate();
            if (!busy) _progressTimer.Stop();
        }

        private void StartProgressTracking(string label, long totalBytes, bool isPull, string localTarget, string serial, string remoteTarget)
        {
            _transferGeneration++;
            _transferActive = true;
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
            _progressBar.Value = 0;
            _progressBar.IsIndeterminate = true;
            _progressLabel.Text = label + " 0%";
            _speedLabel.Text = "Write Speed: starting...";
            _progressTimer.Start();
        }

        private void FinishProgressTracking(bool success, long bytesDone)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<bool, long>(FinishProgressTracking), success, bytesDone);
                return;
            }
            _transferActive = false;
            _transferGeneration++;
            _progressTimer.Stop();
            _transferWatch.Stop();
            _progressBar.IsIndeterminate = false;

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
            if (!_transferActive) return;
            int gen = _transferGeneration;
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
                        if (!_transferActive || gen != _transferGeneration) return;
                        if (rSize > _remoteWrittenBytes) _remoteWrittenBytes = rSize;
                    }
                    catch { }
                    finally { _pollingRemote = false; }
                }
                if (!_transferActive || gen != _transferGeneration) return;
                written = _remoteWrittenBytes;
            }

            if (written > 0 && _totalTransferBytes > 0)
            {
                if (_progressBar.IsIndeterminate) _progressBar.IsIndeterminate = false;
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
                    else if (first.State == "recovery")
                    {
                        _statusBadge.Text = "Recovery Mode";
                        _statusBadge.ForeColor = Color.FromArgb(56, 189, 248);
                    }
                    else if (first.State == "sideload")
                    {
                        _statusBadge.Text = "Sideload Mode";
                        _statusBadge.ForeColor = Color.FromArgb(245, 185, 66);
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
            if (!IsAdbShellReady(dev)) { _storageLabel.Text = ""; return; }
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
                    ListViewItem item = new ListViewItem(sub.Name, 0);
                    item.SubItems.Add("<Folder>");
                    item.SubItems.Add(sub.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                    item.Tag = sub;
                    _localList.Items.Add(item);
                }
                else
                {
                    FileInfo fi = fsi as FileInfo;
                    ListViewItem item = new ListViewItem(fi.Name, GetFileIconIndex(fi.Name));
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
            if (!IsAdbShellReady(dev))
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
                int iconIdx = e.IsDirectory ? 0 : GetFileIconIndex(e.Name);
                ListViewItem item = new ListViewItem(e.Name, iconIdx);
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
            if (!IsAdbShellReady(dev)) return;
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
            if (!IsAdbShellReady(dev) || targets.Count == 0) return;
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
            if (!IsAdbShellReady(dev))
            {
                Log("Connect your phone with USB Debugging or Recovery mode first.");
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
            if (!IsAdbShellReady(dev) || targets.Count == 0) return;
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
            if (!IsAdbShellReady(dev))
            {
                Log("Connect your phone with USB Debugging or Recovery mode first.");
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
            if (!IsAdbShellReady(dev))
            {
                Log("Connect your phone with USB Debugging or Recovery mode first.");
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
                    dlg.BackColor = Color.FromArgb(29, 31, 40);
                    dlg.ForeColor = Color.FromArgb(227, 226, 233);
                }

                Label lbl = new Label { Text = prompt, Left = 14, Top = 14, Width = 360 };
                TextBox tb = new TextBox { Text = defaultValue, Left = 14, Top = 40, Width = 356 };
                Button ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 210, Top = 76, Width = 75 };
                Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 295, Top = 76, Width = 75 };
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
    }
}
