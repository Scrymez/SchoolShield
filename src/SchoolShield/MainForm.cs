using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SchoolShield
{
    /// <summary>
    /// The launcher: a full-screen "desktop" with sections (programs by category, documents, media, files, internet).
    /// In shell mode it cannot be minimized, closed or alt-tabbed away from, and Windows Explorer is not available.
    /// </summary>
    internal sealed class MainForm : Form
    {
        public readonly Config Cfg;
        public UserData User;
        public List<AppEntry> Apps = new List<AppEntry>();

        private readonly Dictionary<string, Section> sections = new Dictionary<string, Section>();
        private readonly List<string> order = new List<string>();
        private readonly Dictionary<string, SidebarButton> buttons = new Dictionary<string, SidebarButton>();
        private readonly Dictionary<string, double> aiCache = new Dictionary<string, double>();
        private readonly System.Windows.Forms.Timer clockTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer hotTimer = new System.Windows.Forms.Timer();

        private Panel sidebar, content, host;
        private HeaderBar header;
        private SearchBox search;
        private readonly System.Windows.Forms.Timer wifiTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer configTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer driveTimer = new System.Windows.Forms.Timer();
        private DateTime configStamp;
        private string driveLetters;                  // null until the first look: drives that were there at the start do not make a toast
        private readonly ToolTip sidebarTips = new ToolTip();
        private Section current;
        private bool suppressSearch;

        private readonly List<Chord> chords = new List<Chord>();
        private HoldOverlay holdOverlay;
        private readonly List<DateTime> clockClicks = new List<DateTime>();
        private KeyboardHook hook;
        private Guard guard;
        private AiGuard ai;
        private FileDialogProxy dialogProxy;
        private DockForm dock;
        private AdminConsoleForm console;
        private Native.RECT originalWorkArea;
        private bool workAreaChanged;
        private bool desktopMode;
        private Button navToggle, navRestore;
        private Panel rail;
        private Label railBell, railStatus;
        private bool navHidden, immersive;

        public MainForm(Config cfg)
        {
            Cfg = cfg;
            Metrics.Init();
            Motion.ConfigureFrom(cfg);
            Ui.Sarcastic = cfg.SarcasticMessages;
            User = UserData.Load();
            // the teacher's centre starts light and large (easy to read); students start dark
            Theme.Apply(User.Theme == "dark");
            Metrics.TextBoost = BoostOf(State.Windowed ? (string.IsNullOrEmpty(User.TextSize) ? "large" : User.TextSize) : "normal");

            Text = "SchoolShield";
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;

            if (State.Windowed)
            {
                // Teacher edition: an ordinary resizable window with a taskbar button, nothing is locked.
                FormBorderStyle = FormBorderStyle.Sizable;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = true;
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Size = new Size(Math.Min(1500, (int)(wa.Width * 0.92)), Math.Min(940, (int)(wa.Height * 0.92)));
                MinimumSize = new Size(Math.Min(900, wa.Width), Math.Min(600, wa.Height));
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            }
            else if (State.Preview)
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                StartPosition = FormStartPosition.CenterScreen;
                Size = new Size(1280, 800);
            }
            else
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ControlBox = false;
                MinimizeBox = false;
                MaximizeBox = false;
                Bounds = Screen.PrimaryScreen.Bounds;
            }

            BuildUi("home");
        }

        // ------------------------------------------------------------------ UI construction

        private void BuildUi(string openSection)
        {
            SuspendLayout();
            foreach (Control c in new List<Control>(ControlsOf(this))) { Controls.Remove(c); c.Dispose(); }
            sections.Clear();
            order.Clear();
            buttons.Clear();
            current = null;

            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Padding = new Padding(0, State.Soft ? 0 : DockForm.BarHeight, 0, 0);

            // sections (only those the administrator enabled)
            if (State.Windowed)
            {
                // The teacher's centre: big buttons with plain names, one file manager for folders and flash drives, Wi-Fi, settings, help.
                AddSectionAlways(new TeacherHomeSection(this));
                AddSectionAlways(new TeacherFilesSection(this));
                AddSectionAlways(new DocsSection(this));
                AddSectionAlways(new MediaSection(this));
                AddSectionAlways(new AppsSection(this));
                AddSectionAlways(new TeacherNetworkSection(this));
                AddSectionAlways(new TeacherSettingsSection(this));
                AddSectionAlways(new TeacherHelpSection(this));
            }
            else
            {
                AddSection(new HomeSection(this));
                AddSection(new AppsSection(this));
                AddSection(new DocsSection(this));
                AddSection(new MediaSection(this));
                AddSection(new FilesSection(this));
                AddSection(new UsbSection(this));
                AddSection(new WebSection(this));
                AddSection(new SystemSection(this));
            }

            content = new Panel();
            content.Dock = DockStyle.Fill;
            content.BackColor = Theme.Background;

            host = new Panel();
            host.Dock = DockStyle.Fill;
            host.BackColor = Theme.Background;

            search = new SearchBox("Поиск программ и файлов…");
            search.Tip = State.Windowed ? "Поиск по названию: в открытой папке или среди программ" : "Поиск программ и файлов";
            search.QueryChanged += delegate { OnSearchChanged(); };

            header = new HeaderBar(search);
            header.BackColor = Theme.Header;
            header.ClockClicked += delegate { OnClockClick(); };

            content.Controls.Add(host);
            content.Controls.Add(header);

            sidebar = new Panel();
            sidebar.Dock = DockStyle.Left;
            sidebar.Width = Metrics.SidebarWidth;
            sidebar.BackColor = Theme.Sidebar;

            // Dock.Top stacks in reverse order of adding, so add the last button first.
            for (int i = order.Count - 1; i >= 0; i--)
            {
                Section s = sections[order[i]];
                SidebarButton b = new SidebarButton(s.Glyph, s.Title);
                string id = s.Id;
                b.MouseUp += delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowSection(id); };
                sidebarTips.SetToolTip(b, State.Windowed ? TeacherTips.ForSection(s.Id, s.Title) : s.Title);
                buttons[id] = b;
                sidebar.Controls.Add(b);
            }
            BrandControl brand = new BrandControl();
            brand.Caption = Cfg.Title;
            sidebar.Controls.Add(brand);

            Controls.Add(content);
            Controls.Add(sidebar);

            navToggle = MakeNavButton("‹");
            navToggle.Location = new Point(Math.Max(0, sidebar.Width - navToggle.Width - 2), Metrics.S(140));
            navToggle.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            navToggle.MouseUp += delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) SetNavHidden(true); };
            sidebar.Controls.Add(navToggle);
            navToggle.BringToFront();
            navRestore = MakeNavButton("›");
            navRestore.Location = new Point(0, Metrics.S(140));
            navRestore.Visible = false;
            navRestore.MouseUp += delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) SetNavHidden(false); };
            content.Controls.Add(navRestore);
            navRestore.BringToFront();
            navHidden = false; immersive = false;
            ResumeLayout();

            rail = new Panel();
            rail.Dock = DockStyle.Right;
            rail.Width = Metrics.S(330);
            rail.BackColor = Theme.Background;
            rail.Padding = new Padding(Metrics.S(12), Metrics.S(6), Metrics.S(12), Metrics.S(12));
            FlowLayoutPanel stack = new FlowLayoutPanel();
            stack.Dock = DockStyle.Fill;
            stack.FlowDirection = FlowDirection.TopDown;
            stack.WrapContents = false;
            stack.BackColor = Theme.Background;
            stack.AutoScroll = true;
            RailCard mesh = new RailCard("Электронный журнал", "МЭШ");
            mesh.Body.Text = "Оценки и домашние задания — на портале школы.";
            MotionButton journal = new MotionButton(BtnKind.Primary, "Открыть журнал", null);
            journal.AutoSize = false;
            journal.Click += delegate { try { OpenUrl("https://myschool.05edu.ru/05/"); } catch { } };
            mesh.Action = journal;
            mesh.Controls.Add(journal);
            RailCard lesson = new RailCard("Сейчас", "");
            railBell = lesson.Body;
            railBell.ForeColor = Theme.Text;
            railBell.Font = Theme.UiFont(11.5f, FontStyle.Bold);
            RailCard pc = new RailCard("Компьютер", "");
            railStatus = pc.Body;
            railStatus.ForeColor = Theme.Muted;
            railStatus.Font = Theme.UiFont(10f);
            railStatus.Text = "Защита 18+ включена\nИгры: по настройке администратора\nВерсия " + AppInfo.VersionString;
            stack.Controls.Add(mesh);
            stack.Controls.Add(lesson);
            stack.Controls.Add(pc);
            rail.Controls.Add(stack);
            EventHandler fitRail = delegate
            {
                int w = Math.Max(Metrics.S(220), rail.ClientSize.Width - Metrics.S(28));
                foreach (Control c in stack.Controls) if (c is RailCard) c.Width = w;
            };
            rail.Resize += delegate { fitRail(rail, EventArgs.Empty); };
            fitRail(rail, EventArgs.Empty);
            Controls.Add(rail);
            if (header != null) header.ShowClock = State.Soft || State.Windowed;
            PlaceHeader();
            ShowSection(sections.ContainsKey(openSection) ? openSection : order[0]);
        }

        private static Button MakeNavButton(string glyph)
        {
            Button b = new Button();
            b.Text = glyph;
            b.Font = Theme.UiFont(12f, FontStyle.Bold);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Theme.Line;
            b.BackColor = Theme.Card;
            b.ForeColor = Theme.Muted;
            b.TabStop = false;
            b.Cursor = Cursors.Hand;
            b.Size = new Size(Metrics.S(20), Metrics.S(56));
            return b;
        }

        /// <summary>Collapsible side menu: the panel leaves the left edge and the content widens; the restore arrow stays visible.</summary>
        public void SetNavHidden(bool hide)
        {
            if (sidebar == null || sidebar.IsDisposed) return;
            navHidden = hide;
            sidebar.Visible = !hide && !immersive;
            if (navRestore != null) { navRestore.Visible = hide && !immersive; navRestore.Location = new Point(0, Math.Max(Metrics.S(60), content.Height / 2)); navRestore.BringToFront(); }
        }

        /// <summary>"Full screen" for an inner page (the built-in browser): hides the header and the side menu without touching system functions.</summary>
        public void SetImmersive(bool on)
        {
            immersive = on;
            if (header != null) header.Visible = !on;
            if (sidebar != null) sidebar.Visible = !on && !navHidden;
            if (navRestore != null) { navRestore.Visible = !on && navHidden; navRestore.BringToFront(); }
        }

        public bool IsImmersive { get { return immersive; } }

        private static IEnumerable<Control> ControlsOf(Control c)
        {
            foreach (Control x in c.Controls) yield return x;
        }

        private void AddSectionAlways(Section s)
        {
            sections[s.Id] = s;
            order.Add(s.Id);
        }

        private void AddSection(Section s)
        {
            if (!Cfg.SectionEnabled(s.Id)) { s.Dispose(); return; }
            sections[s.Id] = s;
            order.Add(s.Id);
        }

        /// <summary>Positions the header from its real width: nothing can overlap on a small screen.</summary>
        private void PlaceHeader()
        {
            if (header == null || header.Width <= 0) return;
            header.Place();
        }

        public void ShowSection(string id)
        {
            if (immersive) SetImmersive(false);
            Section s;
            if (!sections.TryGetValue(id, out s)) return;
            if (current == s) { s.OnShown(); return; }
            bool animate = current != null && IsHandleCreated && Visible && !(s is WebSection) && !(current is WebSection);
            Action swap = delegate
            {
                host.Controls.Clear();
                host.Controls.Add(s);
                current = s;
                foreach (KeyValuePair<string, SidebarButton> kv in buttons) kv.Value.Selected = kv.Key == id;
                if (rail != null && !State.Windowed) rail.Visible = s.Id != "web" && ClientSize.Width >= Metrics.S(1150);
                header.Title = s.Title;
                suppressSearch = true;
                search.ClearQuiet();
                suppressSearch = false;
                UpdateHeader();
                s.OnShown();
                PlayEnter(s);
            };
            if (animate) Fx.Crossfade(host, swap, 240); else swap();
        }

        /// <summary>The tiles of the new page pop in one after another.</summary>
        private static void PlayEnter(Control page) { Fx.PlayEnter(page); }

        private void OnSearchChanged()
        {
            if (suppressSearch || current == null) return;
            string q = search.Query;
            // On pages without a list, searching jumps to the program list.
            if (q.Length > 0 && (current.Id == "home" || current.Id == "system" || current.Id == "web") && sections.ContainsKey("apps"))
            {
                ShowSection("apps");
                suppressSearch = true;
                search.SetQuery(q);
                suppressSearch = false;
            }
            current.OnSearch(q);
        }

        private void UpdateHeader()
        {
            header.ClockText = DateTime.Now.ToString("HH:mm");
            string bell = Bells.Status(Cfg, DateTime.Now);
            header.Subtitle = bell ?? Cfg.Subtitle;
            if (railBell != null) railBell.Text = "Идёт урок: " + (bell ?? Cfg.Subtitle);
        }

        /// <summary>
        /// Teacher's centre, "Games": the teacher forbids or allows games on his computer himself. Saved in his own settings; the background
        /// guard picks it up within a few seconds and closes game windows and programs while it is on.
        /// </summary>
        public void SetTeacherGames(bool block)
        {
            User.BlockGames = block;
            User.Save();
            State.GamesAllowed = !block;
            Log.Write("games", block ? "Учитель запретил игры" : "Учитель разрешил игры");
            ReloadCatalog();                       // game programs leave (or come back to) the list at once
            Ui.Toast(block ? "Игры запрещены: игровые окна и программы будут закрываться." : "Игры снова разрешены.");
        }

        public static float BoostOf(string size)
        {
            return size == "huge" ? 1.4f : size == "large" ? 1.2f : 1f;
        }

        public string TextSizeNow { get { return string.IsNullOrEmpty(User.TextSize) ? (State.Windowed ? "large" : "normal") : User.TextSize; } }

        /// <summary>Teacher's "Text size" buttons: normal / large / huge. The whole centre is rebuilt at the new size.</summary>
        public void SetTextSize(string size)
        {
            User.TextSize = size;
            User.Save();
            Metrics.TextBoost = BoostOf(size);
            string id = current == null ? "home" : current.Id;
            BuildUi(id);
            ReloadCatalog();
        }

        public void ToggleTheme()
        {
            User.Theme = Theme.Dark ? "light" : "dark";
            User.Save();
            Theme.Apply(!Theme.Dark);
            string id = current == null ? "home" : current.Id;
            BuildUi(id);
            ReloadCatalog();
            if (dock != null) dock.ApplyTheme();
        }

        // ------------------------------------------------------------------ lifecycle

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Ui.Sync = this;

            clockTimer.Interval = 1000;
            clockTimer.Tick += delegate { UpdateHeader(); };
            clockTimer.Start();
            if (!State.Windowed) StartDriveWatch();

            if (State.Windowed)
            {
                // Teacher edition: no dock bar, no keyboard hook, no admin chord; the 18+ guard runs in its own background process.
                ReloadCatalog();
                Activate();
                return;
            }

            if (!State.Preview) ReserveDockArea();

            dock = new DockForm(this);
            dock.Show();

            hook = new KeyboardHook();
            hook.Install();   // in preview it blocks nothing
            hook.ZoomCallback = delegate (int dir) { try { BeginInvoke(new Action(delegate { OnZoomKey(dir); })); } catch { } };
            hook.WindowCallback = delegate (int a) { try { BeginInvoke(new Action(delegate { ToggleActiveWindow(); })); } catch { } };

            // The admin chord must be HELD: an accidental press can never open the terminal. Besides the configured chord two
            // built-in ones always work (Fn keys of some laptops hide F12), so an administrator cannot be locked out.
            AddChord(Cfg.AdminHotkey);
            AddChord("Ctrl+Shift+Alt+A");
            AddChord("Ctrl+Shift+Alt+F12");
            holdOverlay = new HoldOverlay();
            hotTimer.Interval = 100;
            hotTimer.Tick += delegate { PollAdminChords(); };
            hotTimer.Start();

            guard = new Guard(Cfg);
            guard.Alert += delegate (ViolationKind k, string detail) { Ui.Violation(k, detail); };
            guard.Start();

            ai = new AiGuard(Cfg);
            ai.Alert += delegate (string m) { Ui.Violation(ViolationKind.Adult, ""); };
            ai.OwnWindowHit += delegate { try { BeginInvoke(new Action(delegate { BlankBrowser(); ShowSection("home"); })); } catch { } };
            ai.Start();

            dialogProxy = new FileDialogProxy(this);      // the launcher's own "Open" / "Save as" windows for a student
            dialogProxy.Start();

            StartInputService();
            wifiTimer.Interval = 15000;
            wifiTimer.Tick += delegate
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { Wifi.Enforce(Cfg); } catch { } });
            };
            wifiTimer.Start();

            // The administrator may flip the "Games" switch in the panel (another process): pick it up without a restart.
            configStamp = Config.Stamp();
            configTimer.Interval = 4000;
            configTimer.Tick += delegate { CheckConfigChange(); };
            configTimer.Start();

            ReloadCatalog();
            Activate();
            if (Cfg.Intro && !State.Windowed) IntroForm.Play(Cfg.Title, Cfg.Subtitle);
        }

        /// <summary>A toast when a flash drive is plugged in or taken out (the "Flash drives" section also refreshes itself).</summary>
        private void StartDriveWatch()
        {
            driveTimer.Interval = 2500;
            driveTimer.Tick += delegate { CheckDrives(); };
            driveTimer.Start();
        }

        private bool drivePolling;

        /// <summary>Looks at the drives on a worker thread (a disc or a network drive can make DriveInfo wait), then tells the window.</summary>
        private void CheckDrives()
        {
            if (drivePolling) return;
            string mode = (Cfg.UsbMode ?? "readonly").ToLowerInvariant();
            if (!Cfg.SectionEnabled("usb") || (mode == "block" && !State.Privileged)) { driveLetters = ""; return; }
            drivePolling = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<DriveEntry> now = null;
                try { now = Drives.List(); } catch { }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        drivePolling = false;
                        if (now != null) ApplyDrives(now);
                    }));
                }
                catch { drivePolling = false; }
            });
        }

        private void ApplyDrives(List<DriveEntry> now)
        {
            try
            {
                List<string> letters = new List<string>();
                foreach (DriveEntry d in now) letters.Add(d.Letter);
                string joined = string.Join(",", letters.ToArray());
                string before = driveLetters;
                driveLetters = joined;
                if (before == null || before == joined) return;
                foreach (DriveEntry d in now)
                    if (("," + before + ",").IndexOf("," + d.Letter + ",", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        Log.Write("usb", "Подключено: " + d.Title);
                        Ui.Toast("Подключена: " + d.Title + ". Откройте раздел «Флешки и диски».");
                    }
            }
            catch { }
        }

        private void CheckConfigChange()
        {
            try
            {
                DateTime stamp = Config.Stamp();
                if (stamp == configStamp) return;
                configStamp = stamp;
                bool before = State.GamesAllowed;
                Config fresh = Config.Load();            // also publishes State.GamesAllowed and State.GameExceptions
                Cfg.AllowGames = fresh.AllowGames;
                Cfg.GameExceptions = fresh.GameExceptions;
                Cfg.UsbMode = fresh.UsbMode;
                Cfg.OwnFileDialogs = fresh.OwnFileDialogs;
                Cfg.Animations = fresh.Animations;
                Cfg.AnimationsOnWeakPcs = fresh.AnimationsOnWeakPcs;
                Cfg.Performance = fresh.Performance;
                Cfg.SarcasticMessages = fresh.SarcasticMessages;
                Motion.ConfigureFrom(Cfg);
                Ui.Sarcastic = Cfg.SarcasticMessages;
                Cfg.AllowedExtensions = fresh.AllowedExtensions;
                if (!State.Soft) UserPolicy.ApplyUsb(Cfg);        // the flash-drive mode takes effect at once
                ReloadCatalog();                          // also after the administrator installed a program from the catalog
                if (before == State.GamesAllowed) return;
                Log.Write("games", State.GamesAllowed ? "Игры разрешены администратором" : "Игры запрещены администратором");
                Ui.Toast(State.GamesAllowed ? "Администратор разрешил игры." : "Игры снова запрещены.");
            }
            catch { }
        }

        private void AddChord(string spec)
        {
            Chord c = new Chord(spec);
            if (!c.Valid) return;
            foreach (Chord x in chords) if (string.Equals(x.Spec, c.Spec, StringComparison.OrdinalIgnoreCase)) return;
            chords.Add(c);
        }

        private bool chordLogged;

        private void PollAdminChords()
        {
            int need = Math.Max(500, Cfg.AdminHotkeyHoldMs);
            int best = 0;
            bool fire = false;
            foreach (Chord c in chords)
            {
                if (c.Poll(need)) fire = true;
                if (c.HeldMs > best) best = c.HeldMs;
            }
            if (best >= 200 && !chordLogged) { chordLogged = true; Log.Write("hotkey", "Админ-комбинация нажата"); }
            if (best == 0) chordLogged = false;
            if (best >= 250 && !fire) holdOverlay.SetProgress(Math.Min(1.0, best / (double)need));
            else holdOverlay.HideNow();
            if (fire)
            {
                Log.Write("hotkey", "Админ-комбинация удержана: открываю терминал");
                ShowAdminConsole();
            }
        }

        /// <summary>7 quick clicks on the clock: an alternative to the keyboard chord.</summary>
        private void OnClockClick()
        {
            if (!Cfg.AdminClickGesture) return;
            DateTime now = DateTime.Now;
            clockClicks.Add(now);
            clockClicks.RemoveAll(delegate (DateTime t) { return (now - t).TotalSeconds > 6; });
            if (clockClicks.Count >= 7)
            {
                clockClicks.Clear();
                Log.Write("hotkey", "Админ-жест: 7 нажатий на часы");
                ShowAdminConsole();
            }
        }

        /// <summary>Without Explorer nobody starts ctfmon, and then Alt+Shift / Ctrl+Shift cannot switch the keyboard layout.</summary>
        private void StartInputService()
        {
            try
            {
                int me = Process.GetCurrentProcess().SessionId;
                foreach (Process p in Process.GetProcessesByName("ctfmon"))
                {
                    try { if (p.SessionId == me) return; } finally { p.Dispose(); }
                }
                Process.Start("ctfmon.exe");
            }
            catch { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && (e.KeyCode == Keys.Oemplus || e.KeyCode == Keys.Add)) { e.Handled = true; e.SuppressKeyPress = true; ZoomBy(0.1); }
            else if (e.Control && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract)) { e.Handled = true; e.SuppressKeyPress = true; ZoomBy(-0.1); }
            else if (e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0)) { e.Handled = true; e.SuppressKeyPress = true; ResetZoom(); }
            else if (e.KeyCode == Keys.Escape && immersive) { e.Handled = true; SetImmersive(false); }
            base.OnKeyDown(e);
        }

        /// <summary>Zoom of the launcher interface only (75..150%), never of the system.</summary>
        private void OnZoomKey(int dir)
        {
            WebSection web = current as WebSection;
            if (web != null && web.HasBuiltInBrowser) { web.ZoomKey(dir); return; }
            if (dir == 0) ResetZoom(); else ZoomBy(dir * 0.1);
        }

        /// <summary>F11: разворачивает и возвращает активное окно. Сторонние разрешённые окна (Word, Блокнот, Paint...) — обычным WinAPI; своё окно — как ToggleMaximize. Ничего не ослабляет и не даёт новых прав.</summary>
        public void ToggleActiveWindow()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                uint pid = 0;
                if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out pid);
                if (fg != IntPtr.Zero && pid != 0 && pid != (uint)Process.GetCurrentProcess().Id && Native.IsWindowVisible(fg) && Native.GetWindow(fg, Native.GW_OWNER) == IntPtr.Zero)
                {
                    string exe = "";
                    try { using (Process p = Process.GetProcessById((int)pid)) exe = p.ProcessName.ToLowerInvariant(); } catch { }
                    if (exe.Length > 0 && Array.IndexOf(Guard.Untouchable, exe) < 0)
                    {
                        if (Native.IsZoomed(fg)) Native.ShowWindow(fg, Native.SW_RESTORE); else Native.ShowWindow(fg, 3);
                        return;
                    }
                }
            }
            catch { }
            ToggleMaximize();
        }

        public void ToggleMaximize()
        {
            if (State.Windowed || State.Preview)
            {
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                Ui.Toast(WindowState == FormWindowState.Maximized ? "Окно развёрнуто" : "Окно восстановлено");
                return;
            }
            SetImmersive(!immersive);
        }

        public void ZoomBy(double delta) { SetZoom(Metrics.UserZoom + (float)delta); }
        public void ResetZoom() { SetZoom(1f); }
        private void SetZoom(float z)
        {
            float v = Math.Max(0.75f, Math.Min(1.5f, (float)Math.Round(z, 2)));
            if (Math.Abs(v - Metrics.UserZoom) < 0.001f) return;
            Metrics.UserZoom = v;
            string id = current == null ? "home" : current.Id;
            BuildUi(id);
            ReloadCatalog();
            Ui.Toast("Масштаб интерфейса: " + Math.Round(v * 100) + "%");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!State.ExitRequested && !State.Soft)
            {
                e.Cancel = true;   // the shell must never go away
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try
            {
                hotTimer.Stop();
                wifiTimer.Stop();
                configTimer.Stop();
                driveTimer.Stop();
                if (holdOverlay != null) holdOverlay.Dispose();
                clockTimer.Stop();
                if (hook != null) hook.Dispose();
                if (guard != null) guard.Dispose();
                if (ai != null) ai.Dispose();
                if (dialogProxy != null) dialogProxy.Dispose();
                if (dock != null) dock.Dispose();
                RestoreWorkArea();
            }
            catch { }
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x020A;
            if (m.Msg == WM_MOUSEWHEEL && (ModifierKeys & Keys.Control) == Keys.Control && !immersive)
            {
                int delta = (short)((long)m.WParam >> 16);
                if (delta != 0) { ZoomBy(delta > 0 ? 0.1 : -0.1); m.Result = IntPtr.Zero; return; }
            }
            if (m.Msg == Native.WM_SYSCOMMAND && !State.Soft && !State.AdminMode)
            {
                int cmd = m.WParam.ToInt32() & 0xFFF0;
                if (cmd == Native.SC_MINIMIZE || cmd == Native.SC_CLOSE) return;
            }
            base.WndProc(ref m);
        }

        // ------------------------------------------------------------------ work area (room for the dock)

        private void ReserveDockArea()
        {
            try
            {
                Native.RECT cur = new Native.RECT();
                if (!Native.SystemParametersInfo(Native.SPI_GETWORKAREA, 0, ref cur, 0)) return;
                originalWorkArea = cur;
                Native.RECT wa = cur;
                wa.Top = Screen.PrimaryScreen.Bounds.Top + DockForm.BarHeight;
                workAreaChanged = Native.SystemParametersInfo(Native.SPI_SETWORKAREA, 0, ref wa, 0);
            }
            catch { }
        }

        private void RestoreWorkArea()
        {
            if (!workAreaChanged) return;
            try
            {
                Native.RECT wa = originalWorkArea;
                Native.SystemParametersInfo(Native.SPI_SETWORKAREA, 0, ref wa, 0);
                workAreaChanged = false;
            }
            catch { }
        }

        // ------------------------------------------------------------------ programs

        public void ReloadCatalog()
        {
            Thread t = new Thread(CatalogThread);
            t.SetApartmentState(ApartmentState.STA);   // Shell.Application is an STA COM object
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>True once the first scan of the installed programs has finished (an empty list is then really empty).</summary>
        public bool CatalogLoaded;

        private void CatalogThread()
        {
            List<AppEntry> list;
            // An empty result right after sign-in is common (the profile is still being prepared): look again a few times.
            for (int attempt = 0; ; attempt++)
            {
                try { list = AppCatalog.Load(Cfg); }
                catch (Exception ex)
                {
                    Log.Write("catalog", ex.Message);
                    list = new List<AppEntry>();
                }

                List<AppEntry> shown = list;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Apps = shown;
                        CatalogLoaded = true;
                        foreach (Section s in sections.Values) s.OnAppsChanged();
                    }));
                }
                catch { return; }

                if (list.Count > 0 || attempt >= 3) break;
                Thread.Sleep(attempt == 0 ? 4000 : 12000);
            }

            int n = 0;
            foreach (AppEntry entry in list)
            {
                Bitmap bmp = AppCatalog.LoadIcon(entry, 64);
                if (bmp == null) continue;
                AppEntry e2 = entry;
                bool flush = (++n % 6) == 0;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        e2.Icon = bmp;
                        if (flush) InvalidateTiles(host);
                    }));
                }
                catch { return; }
            }
            try { BeginInvoke(new Action(delegate { InvalidateTiles(host); })); } catch { }
        }

        private static void InvalidateTiles(Control root)
        {
            if (root == null) return;
            foreach (Control c in root.Controls)
            {
                if (c is TileControl) c.Invalidate();
                else if (c.HasChildren) InvalidateTiles(c);
            }
        }

        public AppEntry FindApp(string name)
        {
            foreach (AppEntry a in Apps)
                if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        public string CategoryName(string id)
        {
            foreach (CategoryRule r in Cfg.CategoryRules) if (r.Id == id) return r.Name;
            return "Другое";
        }

        public List<string> AppNames()
        {
            List<string> names = new List<string>();
            foreach (AppEntry a in Apps) names.Add(a.Name);
            return names;
        }

        public TileControl MakeAppTile(AppEntry e)
        {
            TileControl t = new TileControl(e);
            t.Star = User.IsFavorite(e.Name);
            t.Activated += delegate { LaunchApp(e); };
            t.ContextRequested += delegate { Menus.ForApp(this, e, t); };
            return t;
        }

        public void LaunchApp(AppEntry entry)
        {
            try
            {
                AppCatalog.Launch(entry);
                User.AddRecentApp(entry.Name);
            }
            catch (Exception) { Ui.Toast("Не удалось запустить: " + entry.Name); }
        }

        public void ToggleFavorite(AppEntry e)
        {
            User.ToggleFavorite(e.Name);
            foreach (Section s in sections.Values) s.OnAppsChanged();
        }

        // ------------------------------------------------------------------ files

        public bool IsPictureBlocked(string path, NsfwEngine engine, Bitmap bmpOrNull)
        {
            if (State.AdminMode || engine == null || !Cfg.Ai.Enabled) return false;
            string key = path;
            try { key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks; } catch { }
            double score;
            lock (aiCache)
            {
                if (aiCache.TryGetValue(key, out score)) return score >= Cfg.Ai.Threshold;
            }
            try { score = bmpOrNull != null ? engine.Score(bmpOrNull) : engine.ScoreFile(path); }
            catch { return false; }
            lock (aiCache) aiCache[key] = score;
            bool blocked = score >= Cfg.Ai.Threshold;
            if (blocked) Log.Write("ai", "Картинка скрыта (" + score.ToString("0.00") + "): " + path);
            return blocked;
        }

        public void OpenFile(string path)
        {
            try
            {
                if (!File.Exists(path)) { Ui.Toast("Файл не найден."); return; }
                string ext = Path.GetExtension(path);
                if (Cfg.ForbiddenExtensions.Exists(delegate (string x) { return string.Equals(x, ext, StringComparison.OrdinalIgnoreCase); }))
                {
                    Ui.Violation(ViolationKind.File, Path.GetFileName(path));
                    return;
                }
                if (!State.Privileged && FileRoots.RootOf(FileRoots.ResolveAll(Cfg), path) == null)
                {
                    Ui.Violation(ViolationKind.Folder, Path.GetFileName(path));
                    return;
                }
                if (!FileFilter.Allowed(path, Cfg) && !State.Privileged)
                {
                    Ui.Violation(ViolationKind.File, Path.GetFileName(path));
                    return;
                }
                if (FileKinds.Of(path) == FileKind.Image && Cfg.Ai.Enabled)
                {
                    NsfwEngine engine = NsfwEngine.TryGet();
                    if (engine != null && IsPictureBlocked(path, engine, null))
                    {
                        Ui.Violation(ViolationKind.Adult, Path.GetFileName(path));
                        return;
                    }
                }
                ProcessStartInfo psi = new ProcessStartInfo(path);
                psi.UseShellExecute = true;
                Process.Start(psi);
                User.AddRecentFile(path);
                Log.Write("open", path);
            }
            catch (Exception ex)
            {
                Log.Write("open", "Ошибка открытия " + path + ": " + ex.Message);
                Ui.Toast("Не удалось открыть файл.");
            }
        }

        public void ShowInFiles(string path)
        {
            if (!sections.ContainsKey("files")) return;
            ShowSection("files");
            Section files = sections["files"];
            TeacherFilesSection teacher = files as TeacherFilesSection;
            if (teacher != null) teacher.Reveal(path);
            else ((FilesSection)files).Reveal(path);
        }

        public void OpenUrl(string url)
        {
            try
            {
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return;
                Section web;
                if (sections.TryGetValue("web", out web) && ((WebSection)web).HasBuiltInBrowser)
                {
                    ShowSection("web");
                    ((WebSection)web).Navigate(u.AbsoluteUri);   // goes through the school's site lists
                    Log.Write("web", u.Host);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo(u.AbsoluteUri);
                psi.UseShellExecute = true;
                Process.Start(psi);
                Log.Write("web", u.Host);
            }
            catch { Ui.Toast("Не удалось открыть сайт."); }
        }

        /// <summary>The screen filter found something unacceptable in our own window: leave the page.</summary>
        public void BlankBrowser()
        {
            Section web;
            if (sections.TryGetValue("web", out web)) ((WebSection)web).Blank();
        }

        // ------------------------------------------------------------------ power

        public void Power(bool restart)
        {
            string what = restart ? "перезагрузить" : "выключить";
            if (MessageBox.Show(this, "Точно " + what + " компьютер?\nНе забудьте сохранить работу.", "Питание",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (State.Preview) { Ui.Toast("[предпросмотр] действие пропущено"); return; }
            Log.Write("power", restart ? "restart" : "shutdown");
            try { Process.Start("shutdown.exe", (restart ? "/r" : "/s") + " /t 3"); } catch { }
        }

        // ------------------------------------------------------------------ admin

        public int Strikes { get { return guard == null ? 0 : guard.Strikes; } }

        public void ShowAdminConsole()
        {
            try
            {
                if (console != null && !console.IsDisposed)
                {
                    console.BringUp();
                    return;
                }
                console = new AdminConsoleForm(Cfg, this);
                console.BringUp();
            }
            catch (Exception ex) { Log.Write("admin", "Не удалось открыть терминал: " + ex.Message); }
        }

        /// <summary>Admin only: remove a program from Windows completely.</summary>
        public void UninstallApp(AppEntry app)
        {
            if (!State.Privileged) { Ui.Toast("Удаление доступно только администратору."); return; }
            try
            {
                if (Programs.IsStoreApp(app))
                {
                    if (MessageBox.Show(this, "Удалить приложение «" + app.Name + "» из Windows для всех пользователей?",
                        "Удаление", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    ElevationPrompt prompt = ElevationPrompt.BeginIfNeeded(delegate { Ui.Toast(ElevationPrompt.NotShownHelp); });
                    Programs.UninstallStoreAppAsync(app,
                        delegate (Process p) { BeginInvoke(new Action(delegate { ElevationPrompt.End(prompt); })); WatchThenReload(p); },
                        delegate (string message) { BeginInvoke(new Action(delegate { ElevationPrompt.End(prompt); Ui.Toast(message); })); });
                    return;
                }
                ShowUninstallDialog(app.Name);
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223) Ui.Toast("Не удалось запустить удаление.");
            }
            catch (Exception ex) { Ui.Toast("Не удалось: " + ex.Message); }
        }

        public void ShowUninstallDialog(string preselect)
        {
            if (!State.Privileged) { Ui.Toast("Удаление доступно только администратору."); return; }
            UninstallDialog d = new UninstallDialog(preselect, delegate { try { BeginInvoke(new Action(ReloadCatalog)); } catch { } });
            d.Show();
        }

        private void WatchThenReload(Process p)
        {
            if (p == null) return;
            Thread t = new Thread(delegate ()
            {
                try { p.WaitForExit(); } catch { }
                try { BeginInvoke(new Action(ReloadCatalog)); } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        public void EmptyRecycleBin()
        {
            if (!State.Privileged) { Ui.Toast("Очистка корзины доступна только администратору."); return; }
            if (MessageBox.Show(this, "Очистить корзину навсегда?", "Корзина", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Ui.Toast(RecycleBin.EmptyCurrentUser() ? "Корзина очищена." : "Корзина уже пуста или недоступна.");
        }

        /// <summary>Admin asked for the real Windows desktop: hide the launcher, start explorer.exe.</summary>
        public void EnterDesktopMode()
        {
            desktopMode = true;
            State.EnableAdmin(Cfg.AdminModeMinutes);
            RestoreWorkArea();
            if (dock != null) dock.Hide();
            Hide();
            if (!State.Preview) UserPolicy.DialogLock(false);   // the administrator needs drives and menus on the real desktop
            try { Process.Start("explorer.exe"); }
            catch (Exception ex) { Log.Write("admin", "explorer.exe: " + ex.Message); }
        }

        /// <summary>Back to student mode: stop explorer, show the launcher again.</summary>
        public void LeaveAdminMode()
        {
            State.DisableAdmin();
            if (desktopMode)
            {
                desktopMode = false;
                int me = Process.GetCurrentProcess().SessionId;
                foreach (Process p in Process.GetProcessesByName("explorer"))
                {
                    try { if (p.SessionId == me) p.Kill(); } catch { }
                    finally { p.Dispose(); }
                }
                if (!State.Preview) UserPolicy.DialogLock(true);
                Show();
                if (!State.Preview) ReserveDockArea();
                if (dock != null) dock.Show();
            }
            ShowMenu();
        }

        public void ShowMenu()
        {
            if (desktopMode) return;
            Activate();
            BringToFront();
            Native.SetForegroundWindow(Handle);
        }

        public void ExitSession()
        {
            State.ExitRequested = true;
            if (State.Soft) { Close(); return; }
            Native.ExitWindowsEx(Native.EWX_LOGOFF, 0);
        }
    }
}
