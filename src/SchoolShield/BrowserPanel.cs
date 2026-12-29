using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SchoolShield
{
    /// <summary>Is the Microsoft Edge WebView2 runtime installed? (It ships with Edge and with current Windows 10.)</summary>
    internal static class WebView2Probe
    {
        private static bool? available;

        public static bool Available
        {
            get
            {
                if (available == null)
                {
                    try { available = !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
                    catch { available = false; }
                    Log.Write("web", "WebView2 runtime: " + (available.Value ? "найден" : "не найден"));
                }
                return available.Value;
            }
        }
    }

    /// <summary>
    /// The student's browser, built into the launcher: several tabs, each WebView2 has its own history and gets the same
    /// policy (site lists, ad blocking, restrictions) and the same ad blur. No developer tools, extensions, downloads or
    /// address-bar tricks; the ad blur cannot be switched off from a page.
    /// </summary>
    internal sealed class BrowserPanel : UserControl
    {
        private static readonly HashSet<string> MenuAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "back", "forward", "reload", "copy", "cut", "paste", "selectAll", "undo", "redo"
        };

        private sealed class Tab
        {
            public WebView2 Web = new WebView2();
            public CoreWebView2 Core;
            public bool Started, InternalNav;
            public string PendingUrl = "", CachedHost = "", LastSafeSearch = "";
            public DateTime LastSafeSearchAt = DateTime.MinValue;
            public MotionButton Btn;
        }

        private readonly MainForm main;
        private readonly Config cfg;
        private readonly List<Tab> tabs = new List<Tab>();
        private Tab active;
        private CoreWebView2Environment env;
        private WebPolicy policy;
        private Panel tabsBar = new Panel();
        private readonly Panel bar = new Panel();
        private readonly Panel pages = new Panel();
        private readonly MotionButton back = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton forward = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton reload = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton home = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton full = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton zOut = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton zReset = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton zIn = new MotionButton(BtnKind.Secondary, "", null);
        private readonly MotionButton plus = new MotionButton(BtnKind.Secondary, "+", null);
        private readonly TextBox address = new TextBox();
        private readonly Label shield = new Label();
        private DateTime lastReloadAt = DateTime.MinValue;

        public BrowserPanel(MainForm main)
        {
            this.main = main;
            cfg = main.Cfg;
            Dock = DockStyle.Fill;
            BackColor = Theme.Background;

            tabsBar.Dock = DockStyle.Top;
            tabsBar.Height = 40;
            tabsBar.BackColor = Theme.Background;

            bar.Dock = DockStyle.Top;
            bar.Height = 48;
            bar.BackColor = Theme.Sidebar;

            Tool(back, "\uE72B", 8, "Назад", delegate { Tab t = active; if (t != null && t.Core != null && t.Core.CanGoBack) t.Core.GoBack(); });
            Tool(forward, "\uE72A", 52, "Вперёд", delegate { Tab t = active; if (t != null && t.Core != null && t.Core.CanGoForward) t.Core.GoForward(); });
            Tool(reload, "\uE72C", 96, "Обновить", delegate { Tab t = active; if (t != null && t.Core != null) t.Core.Reload(); });
            Tool(home, "\uE80F", 140, "Домой", delegate { GoHome(); });
            Tool(full, "\uE740", 184, "Во весь экран", delegate { try { main.ToggleMaximize(); } catch { } });
            Tool(zOut, "\u2212", 228, "Меньше", delegate { ZoomStep(-0.1); });
            Tool(zReset, "100", 272, "Сбросить масштаб", delegate { ZoomReset(); });
            Tool(zIn, "+", 316, "Больше", delegate { ZoomStep(0.1); });

            address.Font = Theme.UiFont(12);
            address.BackColor = Theme.Card;
            address.ForeColor = Theme.Text;
            address.BorderStyle = BorderStyle.FixedSingle;
            address.SetBounds(364, 10, 400, 28);
            address.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            address.KeyDown += delegate (object s, KeyEventArgs e)
            {
                Tab t = active;
                if (e.KeyCode == Keys.Enter && policy != null && t != null)
                {
                    e.SuppressKeyPress = true;
                    Navigate(t, policy.ResolveInput(address.Text));
                }
            };

            shield.Text = cfg.Browser.AdBlur ? "\uE72E  реклама размыта" : "";
            shield.Font = Theme.UiFont(9.5f);
            shield.ForeColor = Theme.Muted;
            shield.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            shield.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            shield.SetBounds(0, 10, 180, 28);

            plus.Font = Theme.UiFont(13f, FontStyle.Bold);
            plus.Glyph = "\uE710";
            plus.Text = "";
            plus.AutoSize = false;
            plus.SetBounds(6, 4, 36, 30);
            plus.Click += delegate { NewTab(null); };
            new ToolTip().SetToolTip(plus, "Новая вкладка");
            tabsBar.Controls.Add(plus);

            bar.Controls.Add(back);
            bar.Controls.Add(forward);
            bar.Controls.Add(reload);
            bar.Controls.Add(home);
            bar.Controls.Add(full);
            bar.Controls.Add(zOut);
            bar.Controls.Add(zReset);
            bar.Controls.Add(zIn);
            bar.Controls.Add(address);
            bar.Controls.Add(shield);
            bar.Resize += delegate
            {
                shield.Left = bar.Width - shield.Width - 12;
                address.Width = Math.Max(120, shield.Left - address.Left - 10);
            };

            pages.Dock = DockStyle.Fill;
            pages.BackColor = Theme.Background;

            Controls.Add(pages);
            Controls.Add(bar);
            Controls.Add(tabsBar);
        }

        private void Tool(Button b, string glyph, int x, string tip, EventHandler click)
        {
            b.Text = glyph;
            b.Font = Theme.UiFont(12f, FontStyle.Bold);
            b.AutoSize = false;
            b.Cursor = Cursors.Hand;
            b.SetBounds(x, 6, 40, 36);
            b.Click += click;
            new ToolTip().SetToolTip(b, tip);
        }

        // ------------------------------------------------------------------ start

        public async void EnsureStarted()
        {
            if (policy == null)
            {
                policy = WebPolicy.Load(cfg);
                Log.Write("web", "Политика сайтов: доменов " + policy.BlockedDomains + ", рекламных хостов " + policy.AdHostCount);
            }
            try
            {
                if (env == null)
                {
                    string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SchoolShield", "WebView2");
                    Directory.CreateDirectory(dataDir);
                    CoreWebView2EnvironmentOptions opts = new CoreWebView2EnvironmentOptions();
                    opts.Language = "ru";
                    env = await CoreWebView2Environment.CreateAsync(null, dataDir, opts);
                }
            }
            catch (Exception ex)
            {
                Log.Write("web", "Среда WebView2 не создана: " + ex.Message);
                ShowFailure(ex.Message);
                return;
            }
            if (tabs.Count == 0) { NewTab(null); }
            else { foreach (Tab x in tabs) { if (x.Core == null && !x.Started) { await StartTab(x); } } }
        }

        private Tab NewTab(string url)
        {
            if (policy == null) { policy = WebPolicy.Load(cfg); }
            Tab t = new Tab();
            t.PendingUrl = url ?? "";
            t.Web.Dock = DockStyle.Fill;
            t.Web.DefaultBackgroundColor = Theme.Background;
            t.Web.Visible = false;
            pages.Controls.Add(t.Web);
            t.Btn = new MotionButton(BtnKind.Secondary, "Новая вкладка", null);
            t.Btn.HAlign = StringAlignment.Near;
            t.Btn.Font = Theme.UiFont(10.5f);
            t.Btn.AutoSize = false;
            t.Btn.Height = 30;
            t.Btn.Width = 190;
            t.Btn.Left = 48 + Math.Min(tabs.Count, 8) * 196;
            t.Btn.Top = 4;
            t.Btn.Margin = new Padding(0);
            Tab capture = t;
            t.Btn.MouseUp += delegate (object o, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) SwitchTab(capture);
                else if (e.Button == MouseButtons.Right) CloseTab(capture);
            };
            new ToolTip().SetToolTip(t.Btn, "Левая кнопка — открыть вкладку, правая — закрыть");
            tabsBar.Controls.Add(t.Btn);
            tabs.Add(t);
            SwitchTab(t);
            UpdateTabs();
            // каждая новая вкладка получает свою стартовую страницу; среда создаётся один раз в EnsureStarted
            if (env != null) { var ig = StartTab(t); } else EnsureStarted();
            return t;
        }

        private async Task StartTab(Tab t)
        {
            if (t.Started) return;
            t.Started = true;
            try
            {
                if (env == null)
                {
                    string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SchoolShield", "WebView2");
                    Directory.CreateDirectory(dataDir);
                    CoreWebView2EnvironmentOptions opts = new CoreWebView2EnvironmentOptions();
                    opts.Language = "ru";
                    env = await CoreWebView2Environment.CreateAsync(null, dataDir, opts);
                }
                Task create = t.Web.EnsureCoreWebView2Async(env);
                if (await Task.WhenAny(create, Task.Delay(25000)) != create)
                {
                    t.Started = false;
                    Log.Write("web", "WebView2 не запустился за 25 секунд");
                    ShowFailure("Встроенный браузер не запустился за 25 секунд. Перезапустите лаунчер; если не поможет — сообщите учителю.");
                    return;
                }
                await create;
                t.Core = t.Web.CoreWebView2;
                Configure(t);
                if (cfg.Browser.AdBlur) await t.Core.AddScriptToExecuteOnDocumentCreatedAsync(BuildBlurScript());
                if (!string.IsNullOrEmpty(t.PendingUrl)) { string u = t.PendingUrl; t.PendingUrl = ""; Navigate(t, u); }
                else GoHomeFor(t);
            }
            catch (Exception ex)
            {
                Log.Write("web", "Браузер не запустился: " + ex);
                t.Started = false;
                ShowFailure(ex.Message);
            }
            if (t == active) UpdateTabs();
        }

        // ------------------------------------------------------------------ tabs

        private void SwitchTab(Tab t)
        {
            if (t == null || !tabs.Contains(t)) return;
            active = t;
            foreach (Tab x in tabs) if (x != t && x.Web != null) x.Web.Visible = false;
            if (t.Web != null) { t.Web.Visible = true; t.Web.BringToFront(); }
            UpdateButtons();
            string src = "";
            try { if (t.Core != null) src = t.Core.Source ?? ""; } catch { }
            address.Text = src.StartsWith("data:") ? "" : src;
            UpdateTabs();
        }

        private void CloseTab(Tab t)
        {
            if (t == null || tabs.Count <= 1) { if (tabs.Count == 1 && t != null) { GoHomeFor(t); } return; }
            int idx = tabs.IndexOf(t);
            tabs.Remove(t);
            try { t.Web.Dispose(); } catch { }
            try { if (t.Btn != null) { tabsBar.Controls.Remove(t.Btn); t.Btn.Dispose(); } } catch { }
            int i = 0;
            foreach (Tab x in tabs) { if (x.Btn != null) x.Btn.Left = 48 + i * 196; i++; }
            if (active == t) SwitchTab(tabs[Math.Max(0, Math.Min(idx, tabs.Count - 1))]);
            UpdateTabs();
        }

        private void UpdateTabs()
        {
            foreach (Tab x in tabs)
            {
                if (x.Btn == null) continue;
                x.Btn.Text = x == active ? "▸ " + (TabTitle(x)) : TabTitle(x);
            }
        }

        private string TabTitle(Tab t)
        {
            string title = "";
            try { if (t.Core != null) title = t.Core.DocumentTitle; } catch { }
            if (string.IsNullOrEmpty(title) || title.StartsWith("data:")) title = "Страница";
            if (title.Length > 26) title = title.Substring(0, 25) + "…";
            return title;
        }

        private Tab FindTab(object sender)
        {
            foreach (Tab t in tabs) { if (t.Core == sender || t.Web == sender || (t.Core != null && ReferenceEquals(t.Core, sender))) return t; }
            return active;
        }

        // ------------------------------------------------------------------ zoom

        /// <summary>Scale of the page inside the active tab only (50..200%).</summary>
        public void ZoomStep(double delta)
        {
            try
            {
                Tab t = active;
                if (t == null) return;
                double v = Math.Max(0.5, Math.Min(2.0, Math.Round(t.Web.ZoomFactor + delta, 2)));
                t.Web.ZoomFactor = v;
                Ui.Toast("Масштаб страницы: " + Math.Round(v * 100) + "%");
            }
            catch { }
        }

        public void ZoomReset() { try { Tab t = active; if (t != null) t.Web.ZoomFactor = 1.0; } catch { } }

        /// <summary>Ctrl+plus / Ctrl+minus / Ctrl+0 from the global hook: applied to the active tab only.</summary>
        public void ZoomKey(int dir)
        {
            if (dir == 0) ZoomReset(); else ZoomStep(dir * 0.1);
        }

        private void ShowLoadError(Tab t, CoreWebView2WebErrorStatus status)
        {
            try
            {
                string html = "<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>Страница не открылась</title></head>"
                    + "<body style=\"font-family:Segoe UI,Arial;background:#e9eef6;color:#1b2230;padding:40px\">"
                    + "<h2>Страница не открылась</h2><p>Проверьте подключение к интернету и нажмите «Обновить» сверху. Код: " + status + "</p></body></html>";
                t.InternalNav = true;
                t.Core.NavigateToString(html);
            }
            catch { }
        }

        private void ShowFailure(string message)
        {
            Label l = new Label();
            l.Text = "Не удалось запустить встроенный браузер.\n" + message + "\n\nСообщите учителю.";
            l.ForeColor = Theme.Text;
            l.Font = Theme.UiFont(13);
            l.Dock = DockStyle.Fill;
            l.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            pages.Controls.Add(l);
            l.BringToFront();
        }

        private string BuildBlurScript()
        {
            string js;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("adblur.js"))
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                js = r.ReadToEnd();
            Dictionary<string, object> c = new Dictionary<string, object>();
            c["videoHosts"] = cfg.Browser.VideoSites;
            c["adHosts"] = new List<string>(policy.AdHostList);
            return "window.__ssCfg=" + new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(c) + ";\n" + js;
        }

        // ------------------------------------------------------------------ rules (per tab)

        private void Configure(Tab tab)
        {
            CoreWebView2 core = tab.Core;
            CoreWebView2Settings st = core.Settings;
            st.AreDevToolsEnabled = false;
            st.AreBrowserAcceleratorKeysEnabled = false;
            st.AreDefaultContextMenusEnabled = true;
            st.IsStatusBarEnabled = false;
            st.IsGeneralAutofillEnabled = false;
            st.IsPasswordAutosaveEnabled = false;
            st.IsSwipeNavigationEnabled = false;
            st.IsWebMessageEnabled = false;
            st.AreHostObjectsAllowed = false;

            core.NavigationStarting += delegate (object s, CoreWebView2NavigationStartingEventArgs e) { OnNavigationStarting(tab, e); };
            core.FrameNavigationStarting += delegate (object s, CoreWebView2NavigationStartingEventArgs e) { OnFrameNavigationStarting(tab, e); };
            core.NewWindowRequested += delegate (object s, CoreWebView2NewWindowRequestedEventArgs e) { OnNewWindow(tab, e); };
            core.DownloadStarting += delegate (object s, CoreWebView2DownloadStartingEventArgs e) { OnDownload(tab, e); };
            core.PermissionRequested += delegate (object s, CoreWebView2PermissionRequestedEventArgs e)
            {
                e.State = CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };
            core.ContextMenuRequested += delegate (object s, CoreWebView2ContextMenuRequestedEventArgs e)
            {
                IList<CoreWebView2ContextMenuItem> items = e.MenuItems;
                for (int i = items.Count - 1; i >= 0; i--)
                    if (!MenuAllowed.Contains(items[i].Name ?? "")) items.RemoveAt(i);
            };
            core.DocumentTitleChanged += delegate { CheckTitle(tab); UpdateTabs(); };
            core.SourceChanged += delegate
            {
                string src = (tab.Core != null ? tab.Core.Source : null) ?? "";
                tab.CachedHost = WebPolicy.HostOf(src);
                if (tab == active && !src.StartsWith("data:")) address.Text = src;
                UpdateButtons();
            };
            core.NavigationCompleted += delegate (object s, CoreWebView2NavigationCompletedEventArgs e)
            {
                tab.InternalNav = false;
                UpdateButtons();
                if (!e.IsSuccess)
                {
                    Log.Write("web", "Ошибка загрузки: " + e.WebErrorStatus);
                    if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) ShowLoadError(tab, e.WebErrorStatus);
                    return;
                }
                CheckTitle(tab);
                UpdateTabs();
            };
            core.ProcessFailed += delegate (object s, CoreWebView2ProcessFailedEventArgs e) { OnProcessFailed(tab, e); };

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += delegate (object s, CoreWebView2WebResourceRequestedEventArgs e)
            {
                try
                {
                    string reqHost = WebPolicy.HostOf(e.Request.Uri);
                    string pageHost = tab.CachedHost;
                    if (pageHost.Length == 0) pageHost = WebPolicy.HostOf(core.Source ?? "");
                    if (policy.IsAdRequest(reqHost, pageHost))
                    {
                        e.Response = env.CreateWebResourceResponse(null, 204, "No Content", "");
                        return;
                    }
                    if (!cfg.IsTeacher() && policy.IsYouTubeHost(reqHost)) e.Request.Headers.SetHeader("YouTube-Restrict", "Strict");
                }
                catch { }
            };
        }

        private void OnProcessFailed(Tab tab, CoreWebView2ProcessFailedEventArgs e)
        {
            try
            {
                Log.Write("web", "Сбой процесса WebView2: " + e.ProcessFailedKind);
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    Ui.Toast("Страница не отвечает. Нажмите «Обновить» сверху или откройте другой сайт.");
                    return;
                }
                if ((DateTime.UtcNow - lastReloadAt).TotalSeconds < 10)
                {
                    ShowFailure("Страница перестала отвечать и не открывается заново. Нажмите «Обновить» сверху или откройте другой сайт.");
                    return;
                }
                lastReloadAt = DateTime.UtcNow;
                BeginInvoke(new Action(delegate { try { if (tab.Core != null) tab.Core.Reload(); } catch { } }));
            }
            catch { }
        }

        private void OnNavigationStarting(Tab tab, CoreWebView2NavigationStartingEventArgs e)
        {
            NavDecision d = policy.Check(e.Uri, true, tab.InternalNav && e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
            if (!d.Allowed) { e.Cancel = true; Deny(tab, d, e.Uri); return; }
            Uri u;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out u))
            {
                Uri safe = policy.ApplySafeSearch(u);
                if (!object.ReferenceEquals(safe, u))
                {
                    string target = safe.AbsoluteUri;
                    bool again = string.Equals(target, tab.LastSafeSearch, StringComparison.OrdinalIgnoreCase)
                        && (DateTime.UtcNow - tab.LastSafeSearchAt).TotalSeconds < 3;
                    tab.LastSafeSearch = target;
                    tab.LastSafeSearchAt = DateTime.UtcNow;
                    if (!again)
                    {
                        e.Cancel = true;
                        Tab capture = tab;
                        BeginInvoke(new Action(delegate { TryNavigate(capture, target); }));
                    }
                }
            }
        }

        private void TryNavigate(Tab tab, string url)
        {
            try { if (tab != null && tab.Core != null) tab.Core.Navigate(url); }
            catch (Exception ex) { Log.Write("web", "Переход не удался: " + ex.Message); }
        }

        private void OnFrameNavigationStarting(Tab tab, CoreWebView2NavigationStartingEventArgs e)
        {
            NavDecision d = policy.Check(e.Uri, false, false);
            if (!d.Allowed) { e.Cancel = true; return; }
            if (policy.IsAdRequest(WebPolicy.HostOf(e.Uri), WebPolicy.HostOf(tab.Core.Source ?? ""))) e.Cancel = true;
        }

        private void OnNewWindow(Tab tab, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            if (!e.IsUserInitiated) return;
            string uri = e.Uri;
            BeginInvoke(new Action(delegate
            {
                NavDecision d = policy.Check(uri, true, false);
                if (!d.Allowed) { Deny(tab, d, uri); return; }
                NewTab(uri);
            }));
        }

        private void OnDownload(Tab tab, CoreWebView2DownloadStartingEventArgs e)
        {
            if (cfg.Browser.AllowDownloads) return;
            e.Cancel = true;
            e.Handled = true;
            Log.Write("web", "Скачивание заблокировано: " + e.DownloadOperation.Uri);
            string file = "";
            try { file = System.IO.Path.GetFileName(new Uri(e.DownloadOperation.Uri).AbsolutePath); } catch { }
            Ui.Violation(ViolationKind.Download, file);
        }

        private void CheckTitle(Tab tab)
        {
            try
            {
                string title = tab.Core.DocumentTitle;
                if (policy.IsGameText(title))
                {
                    Log.Write("web", "Игровая страница закрыта: " + title);
                    Ui.Attempts++;
                    ShowHtml(tab, policy.BlockedPage(ViolationKind.Game, "Игры сейчас запрещены администратором.", title, Theme.Dark, Ui.Attempts));
                    return;
                }
                if (!policy.IsBadText(title)) return;
                Log.Write("web", "Запрещённое слово в заголовке страницы: " + title);
                Ui.Attempts++;
                ShowHtml(tab, policy.BlockedPage(ViolationKind.Adult, "На странице обнаружено запрещённое содержимое.", "", Theme.Dark, Ui.Attempts));
            }
            catch { }
        }

        private void Deny(Tab tab, NavDecision d, string uri)
        {
            Log.Write("web", "Заблокировано: " + uri + " — " + d.Reason);
            Ui.Attempts++;
            string html = policy.BlockedPage(d.Kind, d.Reason, d.Host, Theme.Dark, Ui.Attempts);
            Tab capture = tab;
            BeginInvoke(new Action(delegate { ShowHtml(capture, html); }));
        }

        private void UpdateButtons()
        {
            Tab t = active;
            if (t == null || t.Core == null) { back.Enabled = false; forward.Enabled = false; return; }
            back.Enabled = t.Core.CanGoBack;
            forward.Enabled = t.Core.CanGoForward;
        }

        // ------------------------------------------------------------------ public

        public void Navigate(string url) { Tab t = active; if (t == null) { EnsureStarted(); return; } Navigate(t, url); }

        private void Navigate(Tab t, string url)
        {
            if (t.Core == null) { t.PendingUrl = url; if (!t.Started) StartTab(t); return; }
            NavDecision d = policy.Check(url, true, false);
            if (!d.Allowed) { Deny(t, d, url); return; }
            t.Core.Navigate(url);
        }

        public void GoHome() { GoHomeFor(active); }

        private void GoHomeFor(Tab t)
        {
            if (t == null) return;
            string h = cfg.Browser.HomePage;
            if (string.IsNullOrEmpty(h) || h == "start") ShowHtml(t, policy.StartPage(cfg, Theme.Dark));
            else Navigate(t, h);
        }

        private void ShowHtml(Tab t, string html)
        {
            if (t == null || t.Core == null) return;
            t.InternalNav = true;
            t.Core.NavigateToString(html);
        }

        /// <summary>Called when the screen filter found something unacceptable: drop the page.</summary>
        public void Blank()
        {
            Tab t = active;
            if (t == null || t.Core == null) return;
            try { t.Core.Navigate("about:blank"); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Tab t in tabs) { try { t.Web.Dispose(); } catch { } }
                tabs.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
