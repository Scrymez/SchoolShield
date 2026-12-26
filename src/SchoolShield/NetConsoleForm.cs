using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SchoolShield
{
    /// <summary>
    /// Консоль администратора SchoolShield: компьютеры школы в сети. Поиск по UDP, состояние, журнал, запрет игр,
    /// удалённый экран с управлением мышью и клавиатурой (как в AnyDesk, но только в локальной сети и с общим ключом).
    /// Открывается ролью «SchoolShield.exe --netconsole», а также встраивается в панель администратора (embedded = true).
    /// </summary>
    internal sealed class NetConsoleForm : Form
    {
        private readonly TextBox keyBox = new TextBox();
        private readonly Label status = new Label();
        private readonly Panel list = new Panel();
        private readonly Button scanBtn;
        private List<NetComputer> found = new List<NetComputer>();
        private NetSettings settings;
        private bool scanning;

        public NetConsoleForm(bool embedded = false)
        {
            settings = NetSettings.Load();
            Text = "SchoolShield — компьютеры в сети";
            if (!embedded) Fx.FadeIn(this, 200);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1000, 700);
            MinimumSize = new Size(760, 520);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label title = new Label();
            title.Text = "Компьютеры SchoolShield в сети";
            title.Font = Theme.UiFont(16, FontStyle.Bold);
            title.AutoSize = true;
            title.Location = new Point(18, 14);
            Controls.Add(title);

            Label keyLabel = new Label();
            keyLabel.Text = "Ключ сети (одинаковый на всех компьютерах; без него консоль ничего не может)";
            keyLabel.ForeColor = Theme.Muted;
            keyLabel.AutoSize = true;
            keyLabel.Location = new Point(18, 50);
            Controls.Add(keyLabel);

            keyBox.SetBounds(18, 74, 700, 28);
            keyBox.UseSystemPasswordChar = true;
            keyBox.Text = settings.Key ?? "";
            FieldHost host = new FieldHost(keyBox, false);
            host.SetBounds(14, 70, 708, 36);
            Controls.Add(host);

            MotionCheck show = new MotionCheck();
            show.Text = "Показать ключ";
            show.AutoSize = true;
            show.Location = new Point(732, 78);
            show.CheckedChanged += delegate { keyBox.UseSystemPasswordChar = !show.Checked; };
            Controls.Add(show);

            Button save = UiKit.Flat("Сохранить ключ", delegate { SaveKey(); });
            save.AutoSize = false;
            save.SetBounds(18, 112, 190, 40);
            Controls.Add(save);

            scanBtn = UiKit.Accent("Найти компьютеры", delegate { StartScan(); });
            scanBtn.AutoSize = false;
            scanBtn.SetBounds(220, 112, 220, 40);
            Controls.Add(scanBtn);

            status.Text = "Нажмите «Найти компьютеры». На каждом управляемом компьютере должен быть запущен агент: SchoolShield.exe --netagent";
            status.ForeColor = Theme.Muted;
            status.SetBounds(18, 160, 960, 40);
            status.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            status.AutoEllipsis = true;
            Controls.Add(status);

            list.SetBounds(0, 200, 1000, 480);
            list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            list.AutoScroll = true;
            list.BackColor = Theme.Background;
            Controls.Add(list);
        }

        private void SaveKey()
        {
            settings = NetSettings.Load();
            settings.Key = (keyBox.Text ?? "").Trim();
            settings.Save();
            status.Text = settings.Key.Length == 0 ? "Ключ пуст: консоль не сможет управлять компьютерами."
                : "Ключ сохранён в " + NetSettings.FilePath + ". Отпечаток: " + NetAgent.Fingerprint(settings.Key);
            status.ForeColor = Theme.Muted;
        }

        private void StartScan()
        {
            if (scanning) return;
            scanning = true;
            scanBtn.Enabled = false;
            status.ForeColor = Theme.Muted;
            status.Text = "Ищу компьютеры в сети…";
            string key = (keyBox.Text ?? "").Trim();
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<NetComputer> r;
                try { r = NetAgent.Discover(2500, key); }
                catch (Exception ex)
                {
                    try { BeginInvoke(new Action(delegate { scanning = false; scanBtn.Enabled = true; status.Text = "Поиск не удался: " + ex.Message; })); } catch { }
                    return;
                }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        scanning = false;
                        scanBtn.Enabled = true;
                        found = r;
                        status.ForeColor = Theme.Muted;
                        status.Text = found.Count == 0
                            ? "Компьютеров SchoolShield в сети не найдено. Проверьте, что на них запущен агент (SchoolShield.exe --netagent) и ключ тот же."
                            : "Найдено компьютеров: " + found.Count;
                        DrawList();
                    }));
                }
                catch { }
            });
        }

        private void DrawList()
        {
            foreach (Control c in new List<Control>(Ctl(list))) { list.Controls.Remove(c); c.Dispose(); }
            int y = 0;
            foreach (NetComputer c in found)
            {
                Panel card = new Panel();
                card.BackColor = Theme.Card;
                card.SetBounds(12, y, list.ClientSize.Width - 28, 128);
                card.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
                list.Controls.Add(card);

                Label name = new Label();
                name.Text = c.Name;
                name.Font = Theme.UiFont(12, FontStyle.Bold);
                name.ForeColor = Theme.Text;
                name.AutoSize = true;
                name.Location = new Point(14, 10);
                card.Controls.Add(name);

                Label where = new Label();
                where.Text = c.Host + ":" + c.Port + " · SchoolShield " + (c.Version.Length > 0 ? c.Version : "?")
                    + " · редакция: " + (c.Edition == "student" ? "Ученик" : c.Edition == "teacher" ? "Учитель" : (c.Edition.Length > 0 ? c.Edition : "?"));
                where.ForeColor = Theme.Muted;
                where.AutoSize = true;
                where.Location = new Point(16, 42);
                card.Controls.Add(where);

                Label keyInfo = new Label();
                keyInfo.Text = c.KeyOk ? "Ключ сети подходит" : "Ключ не подходит";
                keyInfo.ForeColor = c.KeyOk ? Theme.Success : Theme.Warn;
                keyInfo.AutoSize = true;
                keyInfo.Location = new Point(16, 66);
                card.Controls.Add(keyInfo);

                Label stateLine = new Label();
                stateLine.ForeColor = Theme.Muted;
                stateLine.SetBounds(16, 90, Math.Max(120, card.Width - 500), 28);
                stateLine.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
                stateLine.AutoEllipsis = true;
                card.Controls.Add(stateLine);

                int bx = card.Width - 470;
                AddButton(card, "Состояние", bx, delegate
                {
                    QueryState(c, stateLine);
                });
                AddButton(card, "Удалённый экран", bx + 110, delegate
                {
                    if (!c.KeyOk) { MessageBox.Show(this, "Ключ сети на этом компьютере другой. Впишите тот же ключ в net.json на нём.", "Удалённый экран"); return; }
                    RemoteScreenForm r = new RemoteScreenForm(c, (keyBox.Text ?? "").Trim());
                    r.Show(this);
                });
                AddButton(card, "Запретить игры", bx + 250, delegate { SendGames(c, true, stateLine); });
                AddButton(card, "Разрешить игры", bx + 380, delegate { SendGames(c, false, stateLine); });
                AddButton(card, "Журнал", bx + 500, delegate { ShowLog(c); });

                if (c.KeyOk) QueryState(c, stateLine);
                y += 136;
            }
        }

        private void AddButton(Panel card, string text, int x, Action click)
        {
            Button b = UiKit.Flat(text, delegate { click(); });
            b.AutoSize = false;
            b.Font = Theme.UiFont(9.5f);
            b.SetBounds(x, 12, text.Length > 12 ? 128 : 104, 34);
            b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            card.Controls.Add(b);
        }

        private static IEnumerable<Control> Ctl(Control c)
        {
            foreach (Control x in c.Controls) yield return x;
        }

        private void QueryState(NetComputer c, Label where)
        {
            string key = (keyBox.Text ?? "").Trim();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> r = NetAgent.Call(c, key, "/api/status", "GET", null);
                string text;
                if (r.ContainsKey("ok") && Convert.ToBoolean(r["ok"]) && r.ContainsKey("status"))
                {
                    Dictionary<string, object> st = r["status"] as Dictionary<string, object>;
                    if (st == null) { text = "Ответ без состояния."; }
                    else
                    {
                        List<string> bits = new List<string>();
                        bits.Add("Фильтр 18+: " + (Bool(st, "applied") ? "включён" : "выключен"));
                        bits.Add("охрана: " + (Bool(st, "guard_running") ? "работает" : "не работает"));
                        bits.Add("игры: " + (Bool(st, "block_games") ? "запрещены" : "разрешены"));
                        bits.Add("экран: " + Int(st, "screen_width") + "×" + Int(st, "screen_height"));
                        bits.Add("удалённый ввод: " + (Bool(st, "allow_control") ? (Bool(st, "control_available") ? "доступен" : "нет") : "выключен"));
                        text = string.Join(" · ", bits.ToArray());
                    }
                }
                else text = "Не ответил: " + (r.ContainsKey("error") ? Convert.ToString(r["error"]) : "ошибка");
                try { BeginInvoke(new Action(delegate { where.Text = text; })); } catch { }
            });
        }

        private static bool Bool(Dictionary<string, object> d, string k) { return d.ContainsKey(k) && d[k] is bool && (bool)d[k]; }
        private static int Int(Dictionary<string, object> d, string k) { try { return d.ContainsKey(k) ? Convert.ToInt32(d[k]) : 0; } catch { return 0; } }

        private void SendGames(NetComputer c, bool block, Label where)
        {
            string key = (keyBox.Text ?? "").Trim();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> body = new Dictionary<string, object>();
                body["block"] = block;
                Dictionary<string, object> r = NetAgent.Call(c, key, "/api/games", "POST", body);
                bool ok = r.ContainsKey("ok") && Convert.ToBoolean(r["ok"]);
                string text = ok ? (block ? "Игры запрещены." : "Игры разрешены.") : "Не вышло: " + (r.ContainsKey("error") ? Convert.ToString(r["error"]) : "ошибка");
                try { BeginInvoke(new Action(delegate { where.Text = text; })); } catch { }
            });
        }

        private void ShowLog(NetComputer c)
        {
            string key = (keyBox.Text ?? "").Trim();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> r = NetAgent.Call(c, key, "/api/log?n=80", "GET", null);
                List<string> lines = new List<string>();
                if (r.ContainsKey("lines"))
                {
                    System.Collections.IEnumerable en = r["lines"] as System.Collections.IEnumerable;
                    if (en != null) foreach (object o in en) lines.Add(Convert.ToString(o));
                }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Form f = new Form();
                        f.Text = "Журнал: " + c.Name;
                        f.StartPosition = FormStartPosition.CenterParent;
                        f.ClientSize = new Size(780, 520);
                        f.BackColor = Theme.Background;
                        f.ForeColor = Theme.Text;
                        RichTextBox box = new RichTextBox();
                        box.Dock = DockStyle.Fill;
                        box.BackColor = Color.Black;
                        box.ForeColor = Color.FromArgb(167, 243, 208);
                        box.Font = new Font("Consolas", 10f);
                        box.ReadOnly = true;
                        box.Text = lines.Count > 0 ? string.Join(Environment.NewLine, lines.ToArray())
                            : (r.ContainsKey("error") ? Convert.ToString(r["error"]) : "Журнал пуст.");
                        f.Controls.Add(box);
                        f.Show(this);
                    }));
                }
                catch { }
            });
        }
    }

    /// <summary>
    /// Окно удалённого экрана: снимки каждые ~0,65 с, мышь и клавиатура уходят на управляемый компьютер (как в AnyDesk).
    /// Пока галочка не отмечена — только просмотр.
    /// </summary>
    internal sealed class RemoteScreenForm : Form
    {
        private readonly NetComputer comp;
        private readonly string key;
        private readonly PictureBox box = new PictureBox();
        private readonly CheckBox control = new MotionCheck();
        private readonly Label info = new Label();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private bool busy;
        private bool closed;
        private DateTime lastMove = DateTime.MinValue;

        public RemoteScreenForm(NetComputer comp, string key)
        {
            this.comp = comp;
            this.key = key;
            Text = "Экран: " + comp.Name + " (" + comp.Host + ")";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1100, 760);
            MinimumSize = new Size(720, 520);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10.5f);
            KeyPreview = true;

            control.Text = "Управлять этим компьютером: мышь и клавиатура";
            control.AutoSize = true;
            control.Location = new Point(12, 12);
            Controls.Add(control);

            box.Dock = DockStyle.Fill;
            box.BackColor = Color.Black;
            box.SizeMode = PictureBoxSizeMode.Zoom;
            box.TabStop = false;
            box.MouseDown += OnMouseDown;
            box.MouseUp += OnMouseUp;
            box.MouseMove += OnMouseMove;
            box.MouseWheel += OnWheel;
            Controls.Add(box);

            info.Text = "Загружаю экран…";
            info.ForeColor = Theme.Muted;
            info.Dock = DockStyle.Bottom;
            info.Height = 40;
            info.TextAlign = ContentAlignment.MiddleLeft;
            info.Padding = new Padding(12, 0, 0, 0);
            Controls.Add(info);

            timer.Interval = 650;
            timer.Tick += delegate { Shoot(); };
            Shown += delegate { timer.Start(); Shoot(); };
            FormClosed += delegate { closed = true; timer.Stop(); };
            KeyDown += OnKeyDown;
        }

        private void Shoot()
        {
            if (closed || busy) return;
            busy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                byte[] data = NetAgent.FetchScreen(comp, key, 60, out err);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        busy = false;
                        if (closed) return;
                        if (data != null)
                        {
                            try
                            {
                                Image old = box.Image;
                                box.Image = Image.FromStream(new MemoryStream(data));
                                if (old != null) old.Dispose();
                                info.Text = control.Checked ? "Управление включено." : "Только просмотр. Отметьте галочку, чтобы управлять мышью и клавиатурой.";
                            }
                            catch { info.Text = "Не удалось показать снимок экрана."; }
                        }
                        else
                        {
                            info.Text = "Не удалось получить снимок экрана: " + err + ". На управляемом компьютере должен быть запущен агент (SchoolShield.exe --netagent) и открыт рабочий стол.";
                        }
                    }));
                }
                catch { }
            });
        }

        private void Send(Dictionary<string, object> body)
        {
            if (!control.Checked || closed) return;
            NetComputer c = comp;
            string k = key;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> r = NetAgent.Call(c, k, "/api/input", "POST", body);
                if (r.ContainsKey("ok") && !Convert.ToBoolean(r["ok"]) && r.ContainsKey("error"))
                {
                    string err = Convert.ToString(r["error"]);
                    try { BeginInvoke(new Action(delegate { if (!closed) info.Text = "Управление не принято: " + err; })); } catch { }
                }
            });
        }

        private void Point(MouseEventArgs e, Dictionary<string, object> body)
        {
            Rectangle r = box.ClientRectangle;
            Image img = box.Image;
            int w = img != null ? img.Width : r.Width, h = img != null ? img.Height : r.Height;
            double scale = Math.Min(r.Width / (double)Math.Max(1, w), r.Height / (double)Math.Max(1, h));
            double dw = w * scale, dh = h * scale;
            double ox = (r.Width - dw) / 2, oy = (r.Height - dh) / 2;
            double nx = (e.X - ox) / Math.Max(1, dw), ny = (e.Y - oy) / Math.Max(1, dh);
            body["nx"] = Math.Min(1.0, Math.Max(0.0, nx));
            body["ny"] = Math.Min(1.0, Math.Max(0.0, ny));
        }

        private static int ButtonOf(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) return 3;
            if (e.Button == MouseButtons.Middle) return 2;
            return 1;
        }

        private void OnMouseDown(object s, MouseEventArgs e)
        {
            if (!control.Checked) return;
            Dictionary<string, object> b = new Dictionary<string, object>();
            b["type"] = "down";
            b["button"] = ButtonOf(e);
            Point(e, b);
            Send(b);
        }

        private void OnMouseUp(object s, MouseEventArgs e)
        {
            if (!control.Checked) return;
            Dictionary<string, object> b = new Dictionary<string, object>();
            b["type"] = "up";
            b["button"] = ButtonOf(e);
            Point(e, b);
            Send(b);
        }

        private void OnMouseMove(object s, MouseEventArgs e)
        {
            if (!control.Checked) return;
            if ((DateTime.UtcNow - lastMove).TotalMilliseconds < 120) return;
            lastMove = DateTime.UtcNow;
            Dictionary<string, object> b = new Dictionary<string, object>();
            b["type"] = "move";
            Point(e, b);
            Send(b);
        }

        private void OnWheel(object s, MouseEventArgs e)
        {
            if (!control.Checked) return;
            Dictionary<string, object> b = new Dictionary<string, object>();
            b["type"] = "wheel";
            b["dy"] = e.Delta > 0 ? -1 : 1;
            Send(b);
        }

        private static string KeyName(Keys k)
        {
            switch (k)
            {
                case Keys.Enter: return "return";
                case Keys.Tab: return "tab";
                case Keys.Escape: return "escape";
                case Keys.Back: return "backspace";
                case Keys.Delete: return "delete";
                case Keys.Left: return "left";
                case Keys.Right: return "right";
                case Keys.Up: return "up";
                case Keys.Down: return "down";
                case Keys.Home: return "home";
                case Keys.End: return "end";
                case Keys.PageUp: return "prior";
                case Keys.PageDown: return "next";
                case Keys.Insert: return "insert";
                case Keys.Space: return "space";
            }
            if (k >= Keys.A && k <= Keys.Z) return ((char)('a' + (k - Keys.A))).ToString();
            if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return ((char)('0' + (k - Keys.NumPad0))).ToString();
            return null;
        }

        private void OnKeyDown(object s, KeyEventArgs e)
        {
            if (!control.Checked) return;
            string name = KeyName(e.KeyCode);
            if (name == null) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            string comb = (e.Control ? "ctrl+" : "") + (e.Alt ? "alt+" : "") + (e.Shift ? "shift+" : "") + name;
            Dictionary<string, object> b = new Dictionary<string, object>();
            b["type"] = "key";
            b["combo"] = comb;
            Send(b);
        }
    }
}
