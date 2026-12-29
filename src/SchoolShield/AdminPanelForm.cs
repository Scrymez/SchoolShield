using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SchoolShield
{
    /// <summary>Live output of a PowerShell script (install / remove protection).</summary>
    internal sealed class ScriptRunDialog : Form
    {
        private readonly RichTextBox box = new RichTextBox();
        private readonly Button close;

        public ScriptRunDialog(string title)
        {
            Text = title;
            Fx.FadeIn(this, 180);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(820, 520);
            BackColor = Theme.Background;
            ShowInTaskbar = false;

            box.SetBounds(12, 12, 796, 440);
            box.ReadOnly = true;
            box.BackColor = Color.Black;
            box.ForeColor = Color.FromArgb(74, 222, 128);
            box.Font = new Font("Consolas", 10.5f);
            box.BorderStyle = BorderStyle.None;
            Controls.Add(box);

            close = UiKit.Flat("Выполняется…", delegate { Close(); });
            close.AutoSize = false;
            close.SetBounds(12, 464, 796, 44);
            close.Enabled = false;
            Controls.Add(close);
        }

        private readonly List<string> pending = new List<string>();
        private int exitCode = int.MinValue;

        public void Append(string line)
        {
            if (IsDisposed) return;
            lock (pending)
            {
                if (!IsHandleCreated) { pending.Add(line); return; }
            }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    box.AppendText(line + Environment.NewLine);
                    box.ScrollToCaret();
                }));
            }
            catch { }
        }

        public void Finished(int code)
        {
            lock (pending)
            {
                if (!IsHandleCreated) { exitCode = code; return; }
            }
            ApplyFinished(code);
        }

        private void ApplyFinished(int code)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    close.Text = code == 0 ? "Готово. Закрыть" : "Завершено с ошибкой (код " + code + "). Закрыть";
                    close.Enabled = true;
                }));
            }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            List<string> lines;
            int code;
            lock (pending)
            {
                lines = new List<string>(pending);
                pending.Clear();
                code = exitCode;
            }
            foreach (string l in lines) box.AppendText(l + Environment.NewLine);
            if (code != int.MinValue) ApplyFinished(code);
        }

        /// <summary>Runs a started process, streams nothing itself - call Append from the output callback.</summary>
        public static void Run(IWin32Window owner, string title, Func<Protection.DataReceived, Process> start)
        {
            ScriptRunDialog d = new ScriptRunDialog(title);
            Process p;
            try { p = start(d.Append); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Не удалось запустить: " + ex.Message, title);
                return;
            }
            p.Exited += delegate { d.Finished(SafeExit(p)); };
            d.ShowDialog(owner);
        }

        /// <summary>Runs work on a background thread and streams its lines into the window.</summary>
        public static void RunWork(IWin32Window owner, string title, Func<Action<string>, bool> work)
        {
            RunWorkCode(owner, title, delegate (Action<string> log) { return work(log) ? 0 : 1; });
        }

        /// <summary>
        /// Like <see cref="RunWork"/>, but the work returns an exit code. The window is on screen at once and the work (downloads,
        /// a script) runs on a background thread, so the panel never freezes while it waits for the network or a long script.
        /// </summary>
        public static void RunWorkCode(IWin32Window owner, string title, Func<Action<string>, int> work)
        {
            ScriptRunDialog d = new ScriptRunDialog(title);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                int code = 1;
                try { code = work(d.Append); }
                catch (Exception ex) { d.Append("! " + ex.Message); }
                d.Finished(code);
            });
            d.ShowDialog(owner);
        }

        private static int SafeExit(Process p)
        {
            try { return p.ExitCode; } catch { return -1; }
        }
    }

    /// <summary>
    /// "Self-destruct": removes SchoolShield from the computer completely. Confirmed by typing a word; the work is done by the installer
    /// (SchoolShield-Setup.exe /uninstall /auto ...), which shows its own progress window. This panel closes itself afterwards.
    /// </summary>
    internal sealed class SelfDestructDialog : Form
    {
        private readonly CheckBox purge = new MotionCheck();
        private readonly CheckBox student = new MotionCheck();
        private readonly TextBox confirm = new TextBox();
        private readonly Button go;
        private const string Word = "УДАЛИТЬ";

        public SelfDestructDialog(Config cfg)
        {
            Text = "Самоликвидация SchoolShield";
            Fx.FadeIn(this, 200);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            bool teacher = cfg.IsTeacher();
            int shift = teacher ? 70 : 0;              // the teacher has no student account: the dialog is shorter
            ClientSize = new Size(680, 560 - shift);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10.5f);

            Label title = new Label();
            title.Text = "Самоликвидация";
            title.Font = Theme.UiFont(18, FontStyle.Bold);
            title.ForeColor = Theme.Danger;
            title.SetBounds(20, 14, 640, 40);
            Controls.Add(title);

            Label what = new Label();
            what.Text = teacher
                ? "SchoolShield будет полностью удалён с этого компьютера:\n"
                + "•  выключится защита 18+: семейный DNS, политики браузеров, охрана окон;\n"
                + "•  удалятся Центр учителя, ярлыки и запись в «Установке и удалении программ».\n\n"
                + "Ваши файлы и документы не затрагиваются. Это нельзя отменить. Установить заново можно, скачав SchoolShield с GitHub. Чтобы Windows убрала файлы, занятые работающей программой, потом перезагрузите компьютер."
                : "SchoolShield будет полностью удалён с этого компьютера:\n"
                + "•  вернётся обычный рабочий стол Windows, отключится автовход ученика;\n"
                + "•  снимутся все ограничения: запрет установки, политики браузеров, DNS-фильтр, правила брандмауэра, запрет просмотра дисков;\n"
                + "•  удалятся лаунчер, панель, ярлыки и запись в «Установке и удалении программ».\n\n"
                + "Это нельзя отменить. Установить заново можно, скачав SchoolShield с GitHub. Чтобы Windows убрала файлы, занятые работающей программой, потом перезагрузите компьютер.";
            what.SetBounds(20, 60, 640, 200);
            Controls.Add(what);

            purge.Text = "Удалить также настройки, журнал, списки и модель ИИ (C:\\ProgramData\\SchoolShield)";
            purge.Checked = true;
            purge.AutoSize = true;
            purge.Location = new Point(20, 272);
            Controls.Add(purge);

            bool hasStudent = !cfg.IsTeacher() && Protection.StudentExists(cfg.Install.StudentUser);
            student.Text = "Удалить также учётную запись «" + cfg.Install.StudentUser + "» вместе с её файлами и документами";
            student.AutoSize = true;
            student.Location = new Point(20, 304);
            student.ForeColor = Color.FromArgb(251, 191, 36);
            student.Enabled = hasStudent;
            student.Visible = !teacher;
            Controls.Add(student);
            Label warn = new Label();
            warn.Text = hasStudent ? "Файлы ученика удалятся безвозвратно. Если не уверены, оставьте галочку снятой." : "Учётной записи ученика на этом компьютере нет.";
            warn.ForeColor = Theme.Muted;
            warn.SetBounds(40, 330, 620, 24);
            warn.Visible = !teacher;
            Controls.Add(warn);

            Label ask = new Label();
            ask.Text = "Для подтверждения введите слово " + Word + ":";
            ask.SetBounds(20, 380 - shift, 640, 24);
            Controls.Add(ask);

            confirm.SetBounds(20, 410 - shift, 300, 28);
            confirm.BackColor = Theme.Card;
            confirm.ForeColor = Theme.Text;
            confirm.BorderStyle = BorderStyle.FixedSingle;
            confirm.TextChanged += delegate { go.Enabled = confirm.Text.Trim().ToUpperInvariant() == Word; };
            Controls.Add(confirm);

            go = UiKit.Flat("Самоликвидация", delegate { Run(cfg); });
            go.AutoSize = false;
            go.SetBounds(20, 470 - shift, 300, 44);
            go.BackColor = Theme.Danger;
            go.ForeColor = Color.White;
            go.Enabled = false;
            Controls.Add(go);

            Button cancel = UiKit.Flat("Отмена", delegate { DialogResult = DialogResult.Cancel; Close(); });
            cancel.AutoSize = false;
            cancel.SetBounds(340, 470 - shift, 320, 44);
            Controls.Add(cancel);
            CancelButton = cancel;
        }

        private void Run(Config cfg)
        {
            string setup = System.IO.Path.Combine(AppInfo.InstallDir, "SchoolShield-Setup.exe");
            if (!System.IO.File.Exists(setup))
            {
                MessageBox.Show(this, "Не найден " + setup + ".\nУдалите программу через «Параметры → Приложения» или «Установка и удаление программ».", "Самоликвидация");
                return;
            }
            string args = "/uninstall /auto" + (purge.Checked ? " /purge" : "") + (student.Enabled && student.Checked ? " /removestudent" : "");
            Log.Write("admin", "Самоликвидация: " + args);
            go.Enabled = false;
            bool teacher = cfg.IsTeacher();
            // Windows may ask for the administrator's consent here: wait for the answer off the window thread, so that the dialog never freezes.
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string failure = null;
                try
                {
                    if (teacher) StopOtherCopies();       // the background guard would keep files busy and keep closing windows
                    System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(setup, args);
                    psi.UseShellExecute = true;           // the installer asks for administrator rights itself when this program has none
                    System.Diagnostics.Process.Start(psi);
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    failure = ex.NativeErrorCode == 1223 ? "Запрос прав администратора отклонён. Нажмите «Самоликвидация» ещё раз и подтвердите." : "Не удалось запустить удаление: " + ex.Message;
                }
                catch (Exception ex) { failure = "Не удалось запустить удаление: " + ex.Message; }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (failure == null) { DialogResult = DialogResult.OK; Close(); return; }
                        go.Enabled = confirm.Text.Trim().ToUpperInvariant() == Word;
                        MessageBox.Show(this, failure, "Самоликвидация");
                    }));
                }
                catch { }
            });
        }

        /// <summary>Ends the other running copies of the program (the teacher's background guard) before the installer removes the files.</summary>
        private static void StopOtherCopies()
        {
            int me = System.Diagnostics.Process.GetCurrentProcess().Id;
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("SchoolShield"))
            {
                try { if (p.Id != me) p.Kill(); } catch { }
                finally { p.Dispose(); }
            }
        }
    }

    /// <summary>A flash-drive mode with its Russian name, for combo boxes.</summary>
    internal sealed class UsbModeItem
    {
        public string Value;
        public string Text;
        public override string ToString() { return Text; }

        public static UsbModeItem[] All()
        {
            return new UsbModeItem[] {
                new UsbModeItem { Value = "block", Text = "Закрыты полностью" },
                new UsbModeItem { Value = "readonly", Text = "Только чтение (рекомендуется)" },
                new UsbModeItem { Value = "allow", Text = "Чтение и запись учебных файлов" }
            };
        }

        public static UsbModeItem Find(string value)
        {
            foreach (UsbModeItem i in All()) if (string.Equals(i.Value, value, StringComparison.OrdinalIgnoreCase)) return i;
            return null;
        }
    }

    /// <summary>First-run wizard / "turn protection on": collects the options and runs the installer script.</summary>
    internal sealed class ProtectionWizard : Form
    {
        private readonly Config cfg;
        private readonly TextBox code1 = new TextBox();
        private readonly TextBox code2 = new TextBox();
        private readonly TextBox student = new TextBox();
        private readonly TextBox adminUser = new TextBox();
        private readonly TextBox adminPass = new TextBox();
        private readonly CheckBox samePass = new MotionCheck();
        private readonly TextBox hotkey = new TextBox();
        private readonly ComboBox dns = new ComboBox();
        private readonly ComboBox web = new ComboBox();
        private readonly ComboBox downloads = new ComboBox();
        private readonly ComboBox usb = new ComboBox();
        private readonly CheckBox autologon = new MotionCheck();
        private readonly CheckBox aiModel = new MotionCheck();
        private readonly CheckBox keepCode = new MotionCheck();
        private readonly CheckBox noShell = new MotionCheck();

        public ProtectionWizard(Config cfg, bool alreadyConfigured)
        {
            this.cfg = cfg;
            Text = alreadyConfigured ? "Применить защиту заново" : "Первый запуск: включение защиты";
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Fx.FadeIn(this, 200);
            ClientSize = new Size(640, 760);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10.5f);

            int y = 14;
            Label intro = new Label();
            intro.Text = "Мастер создаст отдельные учётные записи администратора Windows и ученика, настроит запрет установки программ, фильтры сайтов и DNS, "
                + "а затем сделает лаунчер оболочкой Windows. После этого перезагрузите компьютер.";
            intro.SetBounds(20, y, 600, 54);
            intro.ForeColor = Theme.Muted;
            Controls.Add(intro);
            y += 62;

            AddLabel("Код администратора (минимум 8 символов)", y); y += 24;
            code1.SetBounds(20, y, 290, 28); code1.UseSystemPasswordChar = true; Field(code1);
            code2.SetBounds(330, y, 290, 28); code2.UseSystemPasswordChar = true; Field(code2);
            y += 34;
            keepCode.Text = "Оставить прежний код (при повторной настройке)";
            keepCode.AutoSize = true;
            keepCode.Location = new Point(20, y);
            keepCode.Visible = alreadyConfigured && !string.IsNullOrEmpty(cfg.AdminHash);
            keepCode.Checked = keepCode.Visible;
            keepCode.CheckedChanged += delegate { code1.Enabled = code2.Enabled = !keepCode.Checked; };
            code1.Enabled = code2.Enabled = !keepCode.Checked;
            Controls.Add(keepCode);
            y += keepCode.Visible ? 30 : 4;

            AddLabel("Администратор Windows: имя учётной записи", y); AddLabel("Пароль (если не как код)", y, 330); y += 24;
            adminUser.SetBounds(20, y, 290, 28); adminUser.Text = cfg.Install.AdminUser; Field(adminUser);
            adminPass.SetBounds(330, y, 290, 28); adminPass.UseSystemPasswordChar = true; Field(adminPass);
            y += 34;
            samePass.Text = "Пароль администратора Windows такой же, как код администратора";
            samePass.Checked = true;
            samePass.AutoSize = true;
            samePass.Location = new Point(20, y);
            samePass.CheckedChanged += delegate { adminPass.Enabled = !samePass.Checked; };
            adminPass.Enabled = false;
            Controls.Add(samePass);
            y += 30;
            Label adminNote = new Label();
            adminNote.Text = "Создаётся отдельно от ученика. Ей лаунчер открывает обычный рабочий стол Windows. Пароль нигде не хранится.";
            adminNote.SetBounds(20, y, 600, 22);
            adminNote.ForeColor = Theme.Muted;
            Controls.Add(adminNote);
            y += 32;

            AddLabel("Горячая клавиша админа (зажать на 1,5 секунды): нажмите комбинацию в поле", y); y += 24;
            hotkey.SetBounds(20, y, 600, 28);
            hotkey.ReadOnly = true;
            hotkey.Text = cfg.AdminHotkey;
            hotkey.KeyDown += OnHotkeyDown;
            Field(hotkey);
            y += 40;

            AddLabel("Имя учётной записи ученика", y); y += 24;
            student.SetBounds(20, y, 290, 28); student.Text = cfg.Install.StudentUser; Field(student);
            y += 40;

            AddLabel("Фильтр DNS (AdGuardFamily: без рекламы и взрослых сайтов)", y); AddLabel("Интернет", y, 330); y += 24;
            Combo(dns, 20, y, 290, new string[] { "AdGuardFamily", "YandexCloudflare", "Yandex", "Cloudflare", "CleanBrowsing", "None" }, cfg.Install.Dns);
            Combo(web, 330, y, 290, new string[] { "Filter", "Whitelist" }, cfg.Install.WebMode);
            y += 40;

            AddLabel("Скачивания в браузерах", y); AddLabel("Флешки и внешние диски у ученика", y, 330); y += 24;
            Combo(downloads, 20, y, 290, new string[] { "BlockAll", "Dangerous", "Off" }, cfg.Install.Downloads);
            usb.SetBounds(330, y, 290, 28);
            usb.DropDownStyle = ComboBoxStyle.DropDownList;
            usb.Items.AddRange(UsbModeItem.All());
            usb.SelectedItem = UsbModeItem.Find(cfg.UsbMode);
            if (usb.SelectedIndex < 0) usb.SelectedIndex = 1;
            Controls.Add(usb);
            y += 44;

            autologon.Text = "Автоматический вход под учеником при включении ПК";
            autologon.Checked = cfg.Install.AutoLogon;
            autologon.AutoSize = true;
            autologon.Location = new Point(20, y);
            Controls.Add(autologon); y += 30;

            aiModel.Text = "Докачать недостающее для ИИ-фильтра и браузера (Visual C++, WebView2, модель 23 МБ; нужен интернет)";
            aiModel.Checked = true;
            aiModel.Enabled = true;
            aiModel.AutoSize = true;
            aiModel.Location = new Point(20, y);
            Controls.Add(aiModel); y += 30;

            noShell.Text = "Пробный режим: не менять оболочку Windows (рабочий стол останется обычным)";
            noShell.AutoSize = true;
            noShell.Location = new Point(20, y);
            Controls.Add(noShell); y += 44;

            Button go = UiKit.Accent("Включить защиту", delegate { Go(); });
            go.AutoSize = false;
            go.SetBounds(20, y, 300, 44);
            Controls.Add(go);
            Button cancel = UiKit.Flat("Отмена", delegate { DialogResult = DialogResult.Cancel; Close(); });
            cancel.AutoSize = false;
            cancel.SetBounds(340, y, 280, 44);
            Controls.Add(cancel);
            CancelButton = cancel;
        }

        /// <summary>Puts a text box (its bounds already set) into a rounded frame on the form.</summary>
        private void Field(TextBox t)
        {
            Rectangle b = t.Bounds;
            FieldHost h = new FieldHost(t, false);
            h.SetBounds(b.X, b.Y - 4, b.Width, b.Height + 8);
            Controls.Add(h);
        }

        private void AddLabel(string text, int y) { AddLabel(text, y, 20); }

        private void AddLabel(string text, int y, int x)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, 600, 22);
            l.ForeColor = Theme.Muted;
            Controls.Add(l);
        }

        private void Combo(ComboBox c, int x, int y, int w, string[] items, string selected)
        {
            c.SetBounds(x, y, w, 28);
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Theme.Card;
            c.ForeColor = Theme.Text;
            c.Items.AddRange(items);
            c.SelectedItem = selected;
            if (c.SelectedIndex < 0) c.SelectedIndex = 0;
            Controls.Add(c);
        }

        private void OnHotkeyDown(object s, KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            Keys k = e.KeyCode;
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.None) return;
            List<string> parts = new List<string>();
            if (e.Control) parts.Add("Ctrl");
            if (e.Shift) parts.Add("Shift");
            if (e.Alt) parts.Add("Alt");
            if (parts.Count < 2)
            {
                MessageBox.Show(this, "Нужна комбинация минимум из двух клавиш-модификаторов (Ctrl, Shift, Alt) и ещё одной клавиши.", "Горячая клавиша");
                return;
            }
            parts.Add(k.ToString());
            hotkey.Text = string.Join("+", parts);
        }

        private void Go()
        {
            if (!keepCode.Checked)
            {
                if (code1.Text.Length < 8) { MessageBox.Show(this, "Код слишком короткий: нужно минимум 8 символов.", "Код администратора"); return; }
                if (code1.Text != code2.Text) { MessageBox.Show(this, "Коды не совпадают.", "Код администратора"); return; }
            }
            string name = student.Text.Trim();
            if (name.Length == 0 || name.IndexOfAny(new char[] { '\\', '/', '"', '[', ']', ':', ';', '|', '=', ',', '+', '*', '?', '<', '>', '@' }) >= 0)
            {
                MessageBox.Show(this, "Недопустимое имя учётной записи.", "Ученик");
                return;
            }
            string adminName = adminUser.Text.Trim();
            if (adminName.Length == 0 || adminName.IndexOfAny(new char[] { '\\', '/', '"', '[', ']', ':', ';', '|', '=', ',', '+', '*', '?', '<', '>', '@' }) >= 0)
            {
                MessageBox.Show(this, "Недопустимое имя учётной записи администратора.", "Администратор Windows");
                return;
            }
            if (string.Equals(adminName, name, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Администратор Windows и ученик должны быть разными учётными записями.", "Администратор Windows");
                return;
            }
            // The password is typed here and goes to the script through the environment only; it is never saved.
            string adminPassword = null;
            if (!samePass.Checked)
            {
                if (adminPass.Text.Length < 8) { MessageBox.Show(this, "Пароль администратора Windows слишком короткий: нужно минимум 8 символов.", "Администратор Windows"); return; }
                adminPassword = adminPass.Text;
            }
            else if (!keepCode.Checked) adminPassword = code1.Text;
            if (adminPassword == null && !Protection.StudentExists(adminName))
            {
                MessageBox.Show(this, "Для новой учётной записи администратора «" + adminName + "» нужен пароль: введите его в поле справа "
                    + "или снимите «Оставить прежний код» и задайте код (он станет паролем).", "Администратор Windows");
                return;
            }
            try
            {
                Protection.EnsureConfigFiles();
                Config fresh = Config.Load();
                fresh.Install.AdminUser = adminName;
                fresh.AdminHotkey = hotkey.Text;
                fresh.UsbMode = ((UsbModeItem)usb.SelectedItem).Value;
                fresh.Install.StudentUser = name;
                fresh.Install.Dns = (string)dns.SelectedItem;
                fresh.Install.WebMode = (string)web.SelectedItem;
                fresh.Install.Downloads = (string)downloads.SelectedItem;
                fresh.Install.AutoLogon = autologon.Checked;
                fresh.Save();
                cfg.AdminHotkey = fresh.AdminHotkey;
                cfg.UsbMode = fresh.UsbMode;
                cfg.Install = fresh.Install;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить настройки: " + ex.Message, "Ошибка");
                return;
            }

            bool downloadModel = aiModel.Enabled && aiModel.Checked;
            string code = keepCode.Checked ? null : code1.Text;
            bool shellless = noShell.Checked;
            Hide();
            // Everything slow (downloading Visual C++, WebView2 and the model, then the script itself) runs on a background thread:
            // the progress window is on screen at once and the panel stays alive.
            ScriptRunDialog.RunWorkCode(this, "Включение защиты", delegate (Action<string> output)
            {
                if (downloadModel)
                {
                    try
                    {
                        output("Проверяю и докачиваю компоненты (нужен интернет, это может занять несколько минут)…");
                        Prerequisites.Repair(AppInfo.InstallDir, output);
                        NsfwEngine.Reset();
                    }
                    catch (Exception ex) { output("! Компоненты не установлены: " + ex.Message + " (можно повторить на вкладке «ИИ-фильтр»)"); }
                }
                output("Применяю защиту: создаю учётные записи, настраиваю запреты и фильтры…");
                Process p = Protection.StartApply(cfg.Install, cfg.UsbMode, code, adminPassword, shellless, delegate (string l) { output(l); });
                p.WaitForExit();
                try { return p.ExitCode; } catch { return -1; }
            });
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>
    /// The administrator's control panel (desktop icon): status, protection on/off, programs (hide / uninstall),
    /// site lists, AI filter, updates from GitHub, settings, log.
    /// </summary>
    internal sealed class AdminPanelForm : Form
    {
        private readonly Config cfg;
        private readonly Panel nav = new Panel();
        private readonly Panel pageHost = new Panel();
        private readonly Dictionary<string, Func<Control>> builders = new Dictionary<string, Func<Control>>();
        private readonly Dictionary<string, SidebarButton> navButtons = new Dictionary<string, SidebarButton>();
        private readonly List<string> order = new List<string>();
        private string currentId;

        public AdminPanelForm(Config cfg)
        {
            this.cfg = cfg;
            Motion.ConfigureFrom(cfg);
            Ui.Sarcastic = cfg.SarcasticMessages;
            Text = "SchoolShield — панель администратора";
            Fx.FadeIn(this, 240);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1100, 720);
            MinimumSize = new Size(960, 640);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            nav.Dock = DockStyle.Left;
            nav.Width = 240;
            nav.BackColor = Theme.Sidebar;
            pageHost.Dock = DockStyle.Fill;
            pageHost.BackColor = Theme.Background;
            pageHost.Padding = new Padding(20);
            Controls.Add(pageHost);
            Controls.Add(nav);

            if (cfg.IsTeacher())
            {
                // Teacher edition: one screen of switches, nothing about students, shells or installers.
                Text = "SchoolShield — управление фильтром 18+";
                Add("status", "Состояние", BuildTeacherStatus);
                Add("software", "Учебные программы", BuildSoftware);
                Add("lists", "Сайты и слова", BuildTeacherLists);
                Add("ai", "ИИ-фильтр", BuildAi);
                Add("update", "Обновления", delegate { return new UpdatePanel(null, true); });
                Add("log", "Журнал", BuildLog);
                Add("about", "О программе", BuildAbout);
            }
            else
            {
                Add("status", "Состояние", BuildStatus);
                Add("apps", "Программы", BuildApps);
                Add("software", "Учебные программы", BuildSoftware);
                Add("lists", "Сайты и слова", BuildLists);
                Add("ai", "ИИ-фильтр", BuildAi);
                Add("wifi", "Wi-Fi", BuildWifi);
                Add("update", "Обновления", delegate { return new UpdatePanel(null, true); });
                Add("settings", "Настройки", BuildSettings);
                Add("log", "Журнал", BuildLog);
                Add("about", "О программе", BuildAbout);
            }

            Add("net", "Компьютеры в сети", BuildNet);
            for (int i = order.Count - 1; i >= 0; i--) nav.Controls.Add(navButtons[order[i]]);
            BrandControl brand = new BrandControl();
            brand.ForceLabels = true;
            brand.Caption = cfg.IsTeacher() ? "SchoolShield · Учитель" : "SchoolShield";
            nav.Controls.Add(brand);

            Show2("status");
            Shown += delegate
            {
                if (!cfg.IsTeacher() && !Protection.Configured()) OpenWizard();
                AutoRepair();
            };
        }

        private int demoKind;

        private static string NavGlyph(string id)
        {
            switch (id)
            {
                case "status": return "\uE80F";
                case "apps": return "\uE71D";
                case "software": return "\uE896";
                case "lists": return "\uE71C";
                case "ai": return "\uE7B3";
                case "wifi": return "\uE701";
                case "update": return "\uE895";
                case "net": return "\uE968";
                case "settings": return "\uE713";
                case "log": return "\uE8A5";
                default: return "\uE946";
            }
        }

        private void Add(string id, string title, Func<Control> builder)
        {
            builders[id] = builder;
            order.Add(id);
            SidebarButton b = new SidebarButton(NavGlyph(id), title);
            b.ForceLabels = true;
            b.MouseUp += delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Show2(id); };
            navButtons[id] = b;
        }

        private void Show2(string id)
        {
            bool same = currentId == id;
            currentId = id;
            foreach (KeyValuePair<string, SidebarButton> kv in navButtons) kv.Value.Selected = kv.Key == id;
            Action swap = delegate
            {
                foreach (Control c in new List<Control>(Ctl(pageHost))) { pageHost.Controls.Remove(c); c.Dispose(); }
                Control page;
                try { page = builders[id](); }
                catch (Exception ex)
                {
                    Label l = new Label();
                    l.Text = "Не удалось открыть страницу: " + ex.Message;
                    l.AutoSize = true;
                    page = l;
                }
                page.Dock = DockStyle.Fill;
                pageHost.Controls.Add(page);
                Fx.PlayEnter(page);
            };
            // a page that was rebuilt in place (after a button) does not fade; moving to another page does
            if (!same && IsHandleCreated && Visible) Fx.Crossfade(pageHost, swap, 200); else swap();
        }

        private static IEnumerable<Control> Ctl(Control c)
        {
            foreach (Control x in c.Controls) yield return x;
        }

        /// <summary>Opening the panel quietly downloads whatever the AI filter or the browser is missing (needs internet).</summary>
        private void AutoRepair()
        {
            bool missing = false;
            foreach (PrereqItem it in Prerequisites.Check(AppInfo.InstallDir)) if (!it.Ok) missing = true;
            if (!missing) return;
            Label note = new Label();
            note.Text = "Докачиваю недостающие\nкомпоненты…";
            note.Dock = DockStyle.Bottom;
            note.Height = 56;
            note.Padding = new Padding(16, 6, 6, 6);
            note.ForeColor = Theme.Muted;
            note.BackColor = Theme.Sidebar;
            nav.Controls.Add(note);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                try { ok = Prerequisites.Repair(AppInfo.InstallDir, delegate (string l) { Log.Write("prereq", l); }); NsfwEngine.Reset(); }
                catch (Exception ex) { Log.Write("prereq", "Ошибка: " + ex.Message); }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        note.Text = ok ? "Компоненты установлены." : "Не всё удалось докачать.\nСм. вкладку «ИИ-фильтр».";
                        Show2(currentId ?? "status");
                    }));
                }
                catch { }
            });
        }

        private void OpenWizard()
        {
            using (ProtectionWizard w = new ProtectionWizard(cfg, Protection.Configured()))
                w.ShowDialog(this);
            Show2(currentId ?? "status");
        }

        // ---------------------------------------------------------------- small layout helpers

        private static Label Lbl(Control parent, string text, int x, int y, int w, bool muted)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, w, 24);
            if (muted) l.ForeColor = Theme.Muted;
            l.AutoEllipsis = true;
            parent.Controls.Add(l);
            return l;
        }

        private static TextBox Txt(Control parent, int x, int y, int w, string text)
        {
            TextBox t = new TextBox();
            t.Text = text ?? "";
            t.Font = Theme.UiFont(10.5f);
            FieldHost h = new FieldHost(t, false);
            h.SetBounds(x, y - 2, w, 38);
            parent.Controls.Add(h);
            return t;
        }

        private static TextBox Memo(Control parent, int x, int y, int w, int h, string text)
        {
            TextBox t = new TextBox();
            t.Multiline = true;
            t.ScrollBars = ScrollBars.Vertical;
            t.AcceptsReturn = true;
            t.Text = (text ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            t.Font = new Font("Consolas", 10.5f);
            FieldHost host = new FieldHost(t, true);
            host.SetBounds(x, y, w, h);
            parent.Controls.Add(host);
            return t;
        }

        private static CheckBox Chk(Control parent, string text, int x, int y, bool value)
        {
            CheckBox c = new MotionCheck();
            c.Text = text;
            c.Checked = value;
            c.Location = new Point(x, y);
            c.ForeColor = Theme.Text;
            c.Font = Theme.UiFont(10.5f);
            parent.Controls.Add(c);
            return c;
        }

        private static Button Btn(Control parent, string text, int x, int y, int w, bool accent, EventHandler click)
        {
            Button b = accent ? UiKit.Accent(text, click) : UiKit.Flat(text, click);
            b.AutoSize = false;
            b.SetBounds(x, y, w, 40);
            parent.Controls.Add(b);
            return b;
        }

        private void SaveConfig()
        {
            try
            {
                cfg.Save();
                MessageBox.Show(this, cfg.IsTeacher() ? "Сохранено. Изменения вступят в силу при следующем входе в Windows."
                    : "Сохранено. Изменения вступят в силу при следующем входе ученика (или после перезагрузки ПК).", "SchoolShield");
            }
            catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить: " + ex.Message, "Ошибка"); }
        }

        // ---------------------------------------------------------------- status

        private Control BuildStatus()
        {
            Panel p = new Panel();
            bool configured = Protection.Configured();
            int y = 4;
            if (!configured)
            {
                Banner banner = new Banner("Первый запуск. Защита ещё не включена: нажмите «Включить защиту…», задайте код и параметры.");
                banner.SetBounds(0, y, 840, 48);
                p.Controls.Add(banner);
                y += 62;
            }

            string student = cfg.Install.StudentUser;
            Row(p, ref y, "Версия программы", AppInfo.VersionString + "  •  автор: " + Release.Author, true);
            Row(p, ref y, "Оболочка Windows", Protection.ShellRegistered() ? "лаунчер SchoolShield (включено)" : "обычный проводник (защита выключена)", Protection.ShellRegistered());
            bool studentThere = Protection.StudentExists(student);      // each lookup asks Windows: once is enough
            Row(p, ref y, "Учётная запись ученика", student + (studentThere ? " — создана" : " — не создана"), studentThere);
            string winAdmin = cfg.Install.AdminUser;
            bool adminThere = Protection.StudentExists(winAdmin);
            Row(p, ref y, "Администратор Windows", winAdmin + (adminThere ? " — создана (вход: Ctrl+Alt+Del → Выйти → выбрать её)" : " — не создана: нажмите «Применить защиту заново…»"),
                adminThere);
            Row(p, ref y, "Запрет установки и запуска (SRP)", Protection.SrpPresent() ? "включён" : "выключен", Protection.SrpPresent());
            List<PrereqItem> pre = Prerequisites.Check(AppInfo.InstallDir);
            List<string> missing = new List<string>();
            foreach (PrereqItem it in pre) if (!it.Ok) missing.Add(it.Name);
            Row(p, ref y, "ИИ-фильтр и браузер", missing.Count == 0 ? "всё необходимое установлено" : "не хватает: " + string.Join("; ", missing.ToArray()) + " — вкладка «ИИ-фильтр» → «Исправить»", missing.Count == 0);
            Row(p, ref y, "Горячая клавиша админа", cfg.AdminHotkey + " — удерживать " + (cfg.AdminHotkeyHoldMs / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) + " с", true);
            Row(p, ref y, "Папка настроек и журнала", Config.DataDir, true);
            Row(p, ref y, "Игры", cfg.AllowGames ? "РАЗРЕШЕНЫ: ученики могут играть (тумблер ниже)"
                : "ЗАПРЕЩЕНЫ: Яндекс Игры, Poki, CrazyGames, Roblox, Steam и другие игровые сайты и программы закрыты", !cfg.AllowGames);
            y += 14;

            Btn(p, configured ? "Применить защиту заново…" : "Включить защиту…", 0, y, 300, true, delegate { OpenWizard(); });
            Btn(p, "Отключить защиту", 316, y, 240, false, delegate { RemoveProtection(); });
            Btn(p, "Предпросмотр лаунчера", 572, y, 240, false, delegate
            {
                try { Process.Start(AppInfo.ExePath, "--preview"); } catch (Exception ex) { MessageBox.Show(this, ex.Message); }
            });
            y += 56;
            Btn(p, "Перезагрузить компьютер", 0, y, 300, false, delegate
            {
                if (MessageBox.Show(this, "Перезагрузить компьютер сейчас?", "Перезагрузка", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    Process.Start("shutdown.exe", "/r /t 5");
            });
            Btn(p, "Очистить корзины всех пользователей", 316, y, 340, false, delegate
            {
                if (MessageBox.Show(this, "Очистить корзину у ВСЕХ пользователей этого компьютера?", "Корзина", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    RecycleBin.EmptyAllUsersElevated();
                    MessageBox.Show(this, "Очистка запущена в фоне.", "Корзина");
                }
            });
            y += 56;
            Btn(p, cfg.AllowGames ? "Запретить игры" : "Разрешить игры", 0, y, 300, !cfg.AllowGames, delegate { ToggleGames(); });
            Lbl(p, "Тумблер действует сразу, без перезагрузки: лаунчер подхватывает его за несколько секунд.", 316, y + 8, 520, true);
            y += 56;
            SelfDestructButton(p, y);
            return p;
        }

        /// <summary>The red "Self-destruct" button at the bottom of the status page.</summary>
        private void SelfDestructButton(Panel p, int y)
        {
            Button b = Btn(p, "Самоликвидация…", 0, y, 300, false, delegate
            {
                using (SelfDestructDialog d = new SelfDestructDialog(cfg))
                {
                    if (d.ShowDialog(this) == DialogResult.OK) Application.Exit();   // the installer deletes the folder we run from: close first
                }
            });
            b.BackColor = Theme.Danger;
            b.ForeColor = Color.White;
            Lbl(p, "Полное удаление SchoolShield с этого компьютера: защита снимается, рабочий стол возвращается. Нужно подтверждение.", 316, y + 8, 520, true);
        }

        /// <summary>The "Games" switch: allow or forbid mini-games on sites, game launchers and game programs.</summary>
        private void ToggleGames()
        {
            bool allow = !cfg.AllowGames;
            if (allow && MessageBox.Show(this, "Разрешить ученикам игры?\nОткроются Яндекс Игры, Poki, CrazyGames и другие игровые сайты, появятся игровые программы.",
                "Игры", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            cfg.AllowGames = allow;
            try { cfg.Save(); }
            catch (Exception ex)
            {
                cfg.AllowGames = !allow;
                MessageBox.Show(this, "Не удалось сохранить: " + ex.Message, "Ошибка");
                return;
            }
            Log.Write("games", allow ? "Игры разрешены (панель администратора)" : "Игры запрещены (панель администратора)");
            RefreshBrowserPolicies(allow ? "Игры разрешены" : "Игры запрещены");
            Show2("status");
        }

        /// <summary>Chrome, Edge and Firefox read their policies from the registry: rewrite them after the games switch or its exceptions changed.</summary>
        private void RefreshBrowserPolicies(string title)
        {
            if (!Protection.Configured())
            {
                MessageBox.Show(this, "Сохранено. Защита ещё не включена, поэтому политики браузеров появятся при её включении.", title);
                return;
            }
            ScriptRunDialog.Run(this, title + ": обновляю политики браузеров", delegate (Protection.DataReceived output)
            {
                return Protection.StartApply(cfg.Install, cfg.UsbMode, null, true, output);
            });
        }

        private static void Row(Panel p, ref int y, string caption, string value, bool ok)
        {
            StatusRow r = new StatusRow(caption, value, ok);
            r.SetBounds(0, y, 840, 40);
            p.Controls.Add(r);
            y += 46;
        }

        private void RemoveProtection()
        {
            if (MessageBox.Show(this,
                "Защита будет отключена: вернётся обычный рабочий стол, снимутся запреты, фильтры и правила брандмауэра.\n"
                + "Сама программа и настройки останутся. Продолжить?", "Отключение защиты",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            ScriptRunDialog.Run(this, "Отключение защиты", delegate (Protection.DataReceived output) { return Protection.StartRemove(output); });
            Show2("status");
        }

        // ---------------------------------------------------------------- catalog of educational programs

        private Control BuildSoftware()
        {
            Panel p = new Panel();
            CatalogFile cat = Catalog.Load();
            int y = 0;
            Lbl(p, "Бесплатные учебные программы с русским интерфейсом. Отметьте нужные и нажмите «Установить»: программа скачается с официального сайта,", 0, y, 920, true); y += 22;
            Lbl(p, "проверится контрольная сумма, и она тихо установится для всех пользователей. У учеников новые программы появятся сами, в разделе «Учебное ПО».", 0, y, 920, true); y += 28;

            string lang = System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;
            if (!string.Equals(lang, "ru", StringComparison.OrdinalIgnoreCase))
            {
                Label warn = Lbl(p, "Windows установлена не на русском языке: большинство программ каталога откроется на языке Windows. Добавьте русский язык: Параметры → Время и язык.", 0, y, 920, false);
                warn.ForeColor = Color.FromArgb(251, 191, 36);
                y += 28;
            }

            if (cat.items.Count == 0)
            {
                Lbl(p, "Каталог не найден (config\\catalog.json). Обновите SchoolShield на вкладке «Обновления».", 0, y, 800, false);
                return p;
            }

            DataGridView grid = new DataGridView();
            grid.SetBounds(0, y, 840, 430);
            grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            grid.BackgroundColor = Theme.Card;
            grid.BorderStyle = BorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Sidebar;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.BackColor = Theme.Card;
            grid.DefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.SelectionBackColor = Theme.CardHover;
            grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            grid.GridColor = Theme.Line;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;

            DataGridViewCheckBoxColumn cPick = new DataGridViewCheckBoxColumn();
            cPick.HeaderText = "Установить"; cPick.Width = 90;
            DataGridViewTextBoxColumn cName = new DataGridViewTextBoxColumn();
            cName.HeaderText = "Программа"; cName.ReadOnly = true; cName.Width = 190;
            DataGridViewTextBoxColumn cWhat = new DataGridViewTextBoxColumn();
            cWhat.HeaderText = "Для чего"; cWhat.ReadOnly = true; cWhat.Width = 330;
            DataGridViewTextBoxColumn cSize = new DataGridViewTextBoxColumn();
            cSize.HeaderText = "Размер"; cSize.ReadOnly = true; cSize.Width = 70;
            DataGridViewTextBoxColumn cState = new DataGridViewTextBoxColumn();
            cState.HeaderText = "Состояние"; cState.ReadOnly = true; cState.Width = 130;
            grid.Columns.AddRange(cPick, cName, cWhat, cSize, cState);

            List<InstalledProgram> installed = Programs.Enumerate();
            List<CatalogItem> items = new List<CatalogItem>(cat.items);
            items.Sort(delegate (CatalogItem a, CatalogItem b)
            {
                int c = string.Compare(Catalog.CategoryName(a.category), Catalog.CategoryName(b.category), StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase);
            });
            foreach (CatalogItem it in items)
            {
                string ver;
                bool have = Catalog.IsInstalled(it, installed, out ver);
                int row = grid.Rows.Add(false, it.name, Catalog.CategoryName(it.category) + ". " + it.description + " " + it.russian, it.size_mb + " МБ",
                    have ? "установлена" + (ver.Length > 0 ? " " + ver : "") : "не установлена");
                grid.Rows[row].Tag = it;
                if (have) grid.Rows[row].Cells[4].Style.ForeColor = Color.FromArgb(74, 222, 128);
            }
            p.Controls.Add(grid);
            y += 442;

            Label total = Lbl(p, "", 0, y + 8, 300, true);
            total.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            Action recount = delegate
            {
                int mb = 0, n = 0;
                foreach (DataGridViewRow r in grid.Rows)
                    if (r.Cells[0].Value is bool && (bool)r.Cells[0].Value) { n++; mb += ((CatalogItem)r.Tag).size_mb; }
                total.Text = n == 0 ? "Ничего не выбрано" : "Выбрано: " + n + ", скачать около " + mb + " МБ";
            };
            grid.CurrentCellDirtyStateChanged += delegate { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.CellValueChanged += delegate { recount(); };
            recount();

            Button install = Btn(p, "Установить выбранные", 310, y, 250, true, delegate
            {
                List<CatalogItem> pick = new List<CatalogItem>();
                foreach (DataGridViewRow r in grid.Rows)
                    if (r.Cells[0].Value is bool && (bool)r.Cells[0].Value) pick.Add((CatalogItem)r.Tag);
                if (pick.Count == 0) { MessageBox.Show(this, "Отметьте программы галочками.", "Каталог"); return; }
                if (MessageBox.Show(this, "Установить программ: " + pick.Count + "?\nНужен интернет. Установка идёт в фоне, окна установщиков не показываются.",
                    "Установка", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                ScriptRunDialog.RunWork(this, "Установка учебных программ", delegate (Action<string> log)
                {
                    int ok = 0;
                    foreach (CatalogItem it in pick)
                    {
                        log("");
                        log("=== " + it.name);
                        if (!SoftwareInstaller.Install(it, log)) { log("НЕ УСТАНОВЛЕНО: " + it.name); continue; }
                        string ver;
                        if (Catalog.IsInstalled(it, Programs.Enumerate(), out ver)) { ok++; log("Готово: " + it.name + (ver.Length > 0 ? " " + ver : "")); }
                        else
                        {
                            // The installer finished, but the program is not registered for all users: it probably went into the administrator's own profile,
                            // where a student can neither see nor run it (programs run only from Windows and Program Files).
                            log("! Установщик завершился, но программа не появилась в списке установленных для всех пользователей.");
                            log("  Скорее всего, она поставилась только для вашей учётной записи и ученик её не запустит. Удалите её и поставьте вручную в Program Files.");
                            Log.Write("software", it.id + ": не зарегистрирована для всех пользователей после установки");
                        }
                    }
                    SoftwareInstaller.Touch();
                    log("");
                    log("Итог: установлено " + ok + " из " + pick.Count + ".");
                    return ok == pick.Count;
                });
                Show2("software");
            });
            install.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            Button mark = Btn(p, "Отметить не установленные", 576, y, 260, false, delegate
            {
                foreach (DataGridViewRow r in grid.Rows)
                    r.Cells[0].Value = ((string)r.Cells[4].Value).StartsWith("не");
            });
            mark.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            Button site = Btn(p, "Сайт программы", 852, y, 160, false, delegate
            {
                if (grid.CurrentRow == null) return;
                CatalogItem it = (CatalogItem)grid.CurrentRow.Tag;
                try { Process.Start(it.site); } catch { }
            });
            site.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            return p;
        }

        // ---------------------------------------------------------------- teacher edition

        private Control BuildTeacherStatus()
        {
            Panel p = new Panel();
            bool on = Protection.Configured();
            int y = 4;
            if (!on)
            {
                Label banner = new Label();
                banner.Text = "  Фильтр 18+ ещё не включён. Нажмите «Включить фильтр 18+».";
                banner.SetBounds(0, y, 820, 40);
                banner.TextAlign = ContentAlignment.MiddleLeft;
                banner.BackColor = Theme.Accent;
                banner.ForeColor = Theme.OnAccent;
                banner.Font = Theme.UiFont(11, FontStyle.Bold);
                p.Controls.Add(banner);
                y += 56;
            }

            Row(p, ref y, "Версия программы", AppInfo.VersionString + "  •  редакция «Учитель»  •  автор: " + Release.Author, true);
            Row(p, ref y, "Что ограничено", "только материал 18+ (порно, эротика). Установка программ и всё остальное — без ограничений.", true);
            bool policies = Protection.BrowserPoliciesPresent();
            Row(p, ref y, "Браузеры (Chrome, Edge, Firefox)", policies ? "SafeSearch и список закрытых сайтов включены" : "политики не применены", policies);
            string dns = cfg.Install.Dns;
            bool dnsOk = dns == "None" || Protection.DnsFilterActive(dns);
            Row(p, ref y, "Семейный DNS-фильтр", dns == "None" ? "выключен" : dns + (dnsOk ? " — работает" : " — не применён к сетевым адаптерам"), dnsOk);
            bool guardOn = TeacherHost.GuardRunning();
            Row(p, ref y, "Охрана окон и экрана", guardOn ? "работает (значок SchoolShield в области уведомлений)" : (Protection.AutostartPresent()
                ? "не запущена: стартует при входе в Windows или при открытии Центра учителя" : "не включена"), guardOn || Protection.AutostartPresent());
            List<PrereqItem> pre = Prerequisites.Check(AppInfo.InstallDir);
            List<string> missing = new List<string>();
            foreach (PrereqItem it in pre) if (!it.Ok) missing.Add(it.Name);
            Row(p, ref y, "ИИ-фильтр экрана", missing.Count == 0 ? "всё необходимое установлено" : "не хватает: " + string.Join("; ", missing.ToArray()) + " — вкладка «ИИ-фильтр» → «Исправить»", missing.Count == 0);
            Row(p, ref y, "Папка настроек и журнала", Config.DataDir, true);
            y += 10;

            Lbl(p, "Фильтр DNS (AdGuardFamily: без взрослых сайтов, включает SafeSearch)", 0, y, 620, true); y += 26;
            ComboBox dnsBox = new ComboBox();
            dnsBox.SetBounds(0, y, 300, 28);
            dnsBox.DropDownStyle = ComboBoxStyle.DropDownList;
            dnsBox.Items.AddRange(new string[] { "AdGuardFamily", "YandexCloudflare", "Yandex", "Cloudflare", "CleanBrowsing", "None" });
            dnsBox.SelectedItem = cfg.Install.Dns;
            if (dnsBox.SelectedIndex < 0) dnsBox.SelectedIndex = 0;
            p.Controls.Add(dnsBox);
            y += 48;

            Btn(p, on ? "Применить фильтр 18+ заново" : "Включить фильтр 18+", 0, y, 320, true, delegate
            {
                try
                {
                    cfg.Install.Dns = (string)dnsBox.SelectedItem;
                    cfg.Save();
                }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить: " + ex.Message, "Ошибка"); return; }
                ScriptRunDialog.Run(this, "Включение фильтра 18+", delegate (Protection.DataReceived output)
                {
                    return Protection.StartApplyTeacher(cfg.Install, output);
                });
                Show2("status");
            });
            Btn(p, "Отключить фильтр 18+", 336, y, 260, false, delegate
            {
                if (MessageBox.Show(this, "Фильтр 18+ будет отключён: вернутся прежние настройки DNS и браузеров.\nПрограмма останется. Продолжить?",
                    "Отключение фильтра", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                ScriptRunDialog.Run(this, "Отключение фильтра 18+", delegate (Protection.DataReceived output) { return Protection.StartRemove(output); });
                Show2("status");
            });
            Btn(p, "Открыть Центр учителя", 612, y, 220, false, delegate
            {
                try { Process.Start("explorer.exe", "\"" + AppInfo.ExePath + "\""); }   // explorer starts it without administrator rights
                catch (Exception ex) { MessageBox.Show(this, ex.Message); }
            });
            y += 56;
            SelfDestructButton(p, y);
            return p;
        }

        private Control BuildTeacherLists()
        {
            string extraBlock = Path.Combine(Config.DataDir, "blocklist.txt");
            string extraWords = Path.Combine(Config.DataDir, Config.BadWordsExtraFile(cfg));
            Panel p = new Panel();
            Lbl(p, "Дополнительные закрытые сайты (по одному в строке; закрываются и поддомены)", 0, 0, 410, true).AutoSize = false;
            TextBox block = Memo(p, 0, 26, 410, 440, Read(extraBlock));
            Lbl(p, "Дополнительные запрещённые слова в названиях окон (регулярные выражения)", 426, 0, 410, true).AutoSize = false;
            TextBox words = Memo(p, 426, 26, 410, 300, Read(extraWords));
            Label hint = Lbl(p, "Основные списки (десятки тысяч порно- и эротических сайтов, слова) идут с программой и обновляются вместе с ней. "
                + "Здесь только ваши добавки. Ложное срабатывание? Удалите строку или поправьте выражение.", 426, 336, 410, true);
            hint.AutoSize = false;
            hint.Height = 100;
            Btn(p, "Сохранить и применить", 0, 486, 410, true, delegate
            {
                try
                {
                    Write(extraBlock, block.Text);
                    Write(extraWords, words.Text);
                }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить: " + ex.Message); return; }
                ScriptRunDialog.Run(this, "Применение списков", delegate (Protection.DataReceived output)
                {
                    return Protection.StartApplyTeacher(cfg.Install, output);
                });
            });
            Lbl(p, "Слова действуют после следующего входа в Windows, сайты — сразу после применения.", 426, 486, 410, true).AutoSize = false;
            return p;
        }

        // ---------------------------------------------------------------- programs

        private Control BuildApps()
        {
            Panel p = new Panel();
            Label hint = Lbl(p, "Показывайте ученикам только нужное. Правая кнопка мыши на строке — удалить программу из Windows полностью.", 0, 0, 900, true);
            hint.AutoSize = false;

            DataGridView grid = new DataGridView();
            grid.SetBounds(0, 34, 840, 540);
            grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            grid.BackgroundColor = Theme.Card;
            grid.BorderStyle = BorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Sidebar;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.BackColor = Theme.Card;
            grid.DefaultCellStyle.ForeColor = Theme.Text;
            grid.DefaultCellStyle.SelectionBackColor = Theme.CardHover;
            grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
            grid.GridColor = Theme.Line;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;

            DataGridViewTextBoxColumn cName = new DataGridViewTextBoxColumn();
            cName.HeaderText = "Программа"; cName.ReadOnly = true; cName.Width = 380;
            DataGridViewComboBoxColumn cCat = new DataGridViewComboBoxColumn();
            cCat.HeaderText = "Раздел"; cCat.Width = 220; cCat.FlatStyle = FlatStyle.Flat;
            foreach (CategoryRule r in cfg.CategoryRules) cCat.Items.Add(r.Name);
            cCat.Items.Add("Другое");
            DataGridViewCheckBoxColumn cShow = new DataGridViewCheckBoxColumn();
            cShow.HeaderText = "Показывать ученикам"; cShow.Width = 190;
            grid.Columns.AddRange(cName, cCat, cShow);

            List<AppEntry> all = AppCatalog.LoadAll(cfg);
            HashSet<string> visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AppEntry a in AppCatalog.Load(cfg)) visible.Add(a.Name);
            Dictionary<string, string> idByName = new Dictionary<string, string>();
            foreach (CategoryRule r in cfg.CategoryRules) idByName[r.Name] = r.Id;
            idByName["Другое"] = AppCatalog.OtherId;
            foreach (AppEntry a in all)
            {
                string catName = "Другое";
                foreach (CategoryRule r in cfg.CategoryRules) if (r.Id == a.Category) catName = r.Name;
                grid.Rows.Add(a.Name, catName, visible.Contains(a.Name));
            }

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem rm = new ToolStripMenuItem("Удалить из системы…");
            rm.Click += delegate
            {
                if (grid.CurrentRow == null) return;
                string name = Convert.ToString(grid.CurrentRow.Cells[0].Value);
                UninstallDialog d = new UninstallDialog(name, null);
                d.IsAdminPanel = true;
                d.ShowDialog(this);
            };
            menu.Items.Add(rm);
            grid.ContextMenuStrip = menu;
            grid.CellMouseDown += delegate (object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0) { grid.ClearSelection(); grid.Rows[e.RowIndex].Selected = true; grid.CurrentCell = grid.Rows[e.RowIndex].Cells[0]; }
            };
            p.Controls.Add(grid);

            Button save = Btn(p, "Сохранить", 0, 586, 200, true, delegate
            {
                foreach (DataGridViewRow row in grid.Rows)
                {
                    string name = Convert.ToString(row.Cells[0].Value);
                    string catName = Convert.ToString(row.Cells[1].Value);
                    bool show = Convert.ToBoolean(row.Cells[2].Value);

                    cfg.HiddenExact.RemoveAll(delegate (string x) { return string.Equals(x, name, StringComparison.OrdinalIgnoreCase); });
                    cfg.AlwaysShow.RemoveAll(delegate (string x) { return string.Equals(x, name, StringComparison.OrdinalIgnoreCase); });
                    if (!show) cfg.HiddenExact.Add(name);
                    else cfg.AlwaysShow.Add(name);

                    string id = idByName.ContainsKey(catName) ? idByName[catName] : AppCatalog.OtherId;
                    string auto = AppCatalog.Classify(AutoOnly(), name);
                    if (id == auto) cfg.AppCategories.Remove(name); else cfg.AppCategories[name] = id;
                }
                SaveConfig();
            });
            save.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            Button rmAll = Btn(p, "Все установленные программы…", 216, 586, 300, false, delegate
            {
                UninstallDialog d = new UninstallDialog(null, null);
                d.IsAdminPanel = true;
                d.ShowDialog(this);
            });
            rmAll.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            return p;
        }

        private Config AutoOnly()
        {
            Config c = new Config();
            c.AppCategories = new Dictionary<string, string>();
            c.CategoryRules = cfg.CategoryRules;
            return c;
        }

        // ---------------------------------------------------------------- site and word lists

        private Control BuildLists()
        {
            Panel p = new Panel();
            Lbl(p, "Запрещённые сайты (по одному в строке)", 0, 0, 400, true);
            TextBox block = Memo(p, 0, 26, 400, 440, Read(Config.BlocklistPath));
            Lbl(p, "Разрешённые сайты (режим «Whitelist»)", 416, 0, 400, true);
            TextBox white = Memo(p, 416, 26, 400, 200, Read(Config.WhitelistPath));
            Lbl(p, "Запрещённые слова в заголовках окон (регулярные выражения)", 416, 236, 500, true);
            TextBox words = Memo(p, 416, 262, 400, 204, Read(Config.BadWordsPath));
            Btn(p, "Сохранить и применить к браузерам", 0, 486, 400, true, delegate
            {
                try
                {
                    Write(Config.BlocklistPath, block.Text);
                    Write(Config.WhitelistPath, white.Text);
                    Write(Config.BadWordsPath, words.Text);
                }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить: " + ex.Message); return; }
                ScriptRunDialog.Run(this, "Применение списков", delegate (Protection.DataReceived output)
                {
                    return Protection.StartApply(cfg.Install, cfg.UsbMode, null, true, output);
                });
            });
            Lbl(p, "Слова действуют после перезагрузки ПК, сайты — после применения (кнопка слева).", 416, 486, 460, true);
            return p;
        }

        private static string Read(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : ""; } catch { return ""; }
        }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        }

        // ---------------------------------------------------------------- AI filter

        private Control BuildAi()
        {
            Panel p = new Panel();
            p.AutoScroll = true;
            int y = 0;
            Lbl(p, "Локальный ИИ-фильтр изображений: Yahoo open_nsfw (лицензия BSD-2) и ONNX Runtime. Работает на процессоре,", 0, y, 900, true); y += 24;
            Lbl(p, cfg.IsTeacher()
                ? "ничего не отправляет в интернет. Проверяет экран и закрывает окно, где показано порно или эротика."
                : "ничего не отправляет в интернет. Проверяет экран ученика и скрывает неприемлемые картинки в галерее.", 0, y, 900, true); y += 40;

            Lbl(p, "Что нужно для работы (проверяется и докачивается автоматически):", 0, y, 800, false); y += 30;
            List<Label> marks = new List<Label>();
            foreach (PrereqItem it in Prerequisites.Check(AppInfo.InstallDir))
            {
                Label l = Lbl(p, (it.Ok ? "✔  " : "✘  ") + it.Name + " — " + it.Detail, 12, y, 900, false);
                l.ForeColor = it.Ok ? Color.FromArgb(74, 222, 128) : Color.FromArgb(248, 113, 113);
                marks.Add(l);
                y += 28;
            }
            y += 8;
            Btn(p, "Исправить: скачать и установить недостающее", 0, y, 380, true, delegate
            {
                ScriptRunDialog.RunWork(this, "Установка компонентов", delegate (Action<string> log)
                {
                    bool ok = Prerequisites.Repair(AppInfo.InstallDir, log);
                    NsfwEngine.Reset();
                    return ok;
                });
                Show2("ai");
            });
            Btn(p, "Проверить запуск ИИ", 396, y, 260, false, delegate
            {
                NsfwEngine.Reset();
                NsfwEngine e = NsfwEngine.TryGet();
                if (e == null)
                {
                    MessageBox.Show(this, "ИИ-фильтр не запускается.\n\n" + NsfwEngine.LastError + "\n\nНажмите «Исправить». Подробности в журнале.", "ИИ-фильтр");
                    return;
                }
                try
                {
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(224, 224))
                    {
                        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp)) g.Clear(System.Drawing.Color.Gray);
                        e.Score(bmp);
                    }
                    MessageBox.Show(this, "ИИ-фильтр работает. Проверка одного кадра: " + sw.ElapsedMilliseconds + " мс.", "ИИ-фильтр");
                }
                catch (Exception ex) { MessageBox.Show(this, "Ошибка при проверке: " + Prerequisites.Describe(ex), "ИИ-фильтр"); }
            });
            y += 60;

            Btn(p, "Проверить картинку…", 0, y, 260, false, delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Filter = "Изображения|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff";
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    NsfwEngine e = NsfwEngine.TryGet();
                    if (e == null) { MessageBox.Show(this, "ИИ-фильтр недоступен: " + NsfwEngine.LastError, "ИИ-фильтр"); return; }
                    try
                    {
                        double sc = e.ScoreFile(ofd.FileName);
                        MessageBox.Show(this, "Вероятность неприемлемого содержимого: " + (sc * 100).ToString("0.0") + "%\n"
                            + (sc >= cfg.Ai.Threshold ? "Картинка была бы ЗАБЛОКИРОВАНА." : "Картинка была бы показана."), "Результат");
                    }
                    catch (Exception ex) { MessageBox.Show(this, "Не удалось проверить: " + ex.Message, "ИИ-фильтр"); }
                }
            });
            y += 56;

            CheckBox enabled = Chk(p, "Включить ИИ-фильтр экрана и галереи", 0, y, cfg.Ai.Enabled); y += 32;
            CheckBox tiles = Chk(p, "Дополнительно проверять четверти экрана (находит мелкие картинки, но нагружает процессор)", 0, y, cfg.Ai.Tiles); y += 32;
            CheckBox gallery = Chk(p, "Скрывать неприемлемые картинки в разделе «Фото, видео, музыка»", 0, y, cfg.Ai.HideInGallery); y += 40;

            Lbl(p, "Порог срабатывания, %:", 0, y, 200, true);
            NumericUpDown th = new NumericUpDown();
            th.SetBounds(210, y - 2, 80, 28); th.Minimum = 50; th.Maximum = 99; th.Value = (decimal)Math.Max(50, Math.Min(99, cfg.Ai.Threshold * 100));
            p.Controls.Add(th);
            Lbl(p, "Проверка каждые, мс:", 320, y, 200, true);
            NumericUpDown iv = new NumericUpDown();
            iv.SetBounds(520, y - 2, 90, 28); iv.Minimum = 1000; iv.Maximum = 30000; iv.Increment = 500; iv.Value = Math.Max(1000, Math.Min(30000, cfg.Ai.IntervalMs));
            p.Controls.Add(iv);
            y += 44;
            Lbl(p, cfg.IsTeacher() ? "Ниже порог — строже, но больше ложных срабатываний (для учителей рекомендуется 93)."
                : "Ниже порог — строже, но больше ложных срабатываний (рекомендуется 90).", 0, y, 800, true); y += 44;

            Btn(p, "Сохранить", 0, y, 200, true, delegate
            {
                cfg.Ai.Enabled = enabled.Checked;
                cfg.Ai.Tiles = tiles.Checked;
                cfg.Ai.HideInGallery = gallery.Checked;
                cfg.Ai.Threshold = (double)th.Value / 100.0;
                cfg.Ai.IntervalMs = (int)iv.Value;
                SaveConfig();
            });
            return p;
        }

        // ---------------------------------------------------------------- Wi-Fi

        private Control BuildWifi()
        {
            Panel p = new Panel();
            if (!Wifi.Available)
            {
                Lbl(p, "На этом компьютере нет адаптера Wi-Fi (или служба WLAN отключена). Проводная сеть настраивать не нужно.", 0, 0, 900, true);
                return p;
            }
            Lbl(p, "Ученики видят и могут включать только сети из этого списка. Пароль хранит Windows (в зашифрованном виде), ученик его не видит.", 0, 0, 900, true);
            Lbl(p, "Так телефон-«точка доступа» не поможет обойти фильтры.", 0, 22, 900, true);

            ListView list = new ListView();
            list.SetBounds(0, 56, 840, 330);
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.Text;
            list.BorderStyle = BorderStyle.None;
            list.Columns.Add("Сеть", 300);
            list.Columns.Add("Сигнал", 80);
            list.Columns.Add("Защита", 90);
            list.Columns.Add("Сохранена", 100);
            list.Columns.Add("Разрешена ученикам", 220);
            p.Controls.Add(list);

            Action refresh = null;
            Action<bool> fill = delegate (bool rescan)
            {
                list.Items.Clear();
                List<WifiNetwork> nets = Wifi.Scan(rescan);
                HashSet<string> seen = new HashSet<string>();
                foreach (WifiNetwork n in nets)
                {
                    seen.Add(n.Ssid);
                    ListViewItem it = new ListViewItem(n.Ssid + (n.Connected ? "  (подключено)" : ""));
                    it.SubItems.Add(n.Signal + "%");
                    it.SubItems.Add(n.Secured ? "пароль" : "открытая");
                    it.SubItems.Add(n.HasProfile ? "да" : "нет");
                    it.SubItems.Add(cfg.Wifi.AllowedSsids.Contains(n.Ssid) ? "да" : (cfg.Wifi.AllowedSsids.Count == 0 && n.HasProfile ? "да (список пуст — все сохранённые)" : "нет"));
                    it.Tag = n.Ssid;
                    list.Items.Add(it);
                }
                foreach (string prof in Wifi.Profiles())
                {
                    if (seen.Contains(prof)) continue;
                    ListViewItem it = new ListViewItem(prof + "  (вне зоны)");
                    it.SubItems.Add("—");
                    it.SubItems.Add("?");
                    it.SubItems.Add("да");
                    it.SubItems.Add(cfg.Wifi.AllowedSsids.Contains(prof) || cfg.Wifi.AllowedSsids.Count == 0 ? "да" : "нет");
                    it.Tag = prof;
                    list.Items.Add(it);
                }
            };
            refresh = delegate { fill(true); };

            Btn(p, "Обновить список", 0, 400, 200, false, delegate { fill(true); });
            Btn(p, "Добавить / изменить сеть…", 216, 400, 260, true, delegate
            {
                string ssid = list.SelectedItems.Count > 0 ? ((string)list.SelectedItems[0].Tag) : "";
                using (WifiAddDialog d = new WifiAddDialog(ssid))
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string err;
                    if (!Wifi.AddProfile(d.Ssid, d.Password, d.Security, out err)) { MessageBox.Show(this, err, "Wi-Fi"); return; }
                    if (!cfg.Wifi.AllowedSsids.Contains(d.Ssid)) cfg.Wifi.AllowedSsids.Add(d.Ssid);
                    try { cfg.Save(); } catch (Exception ex) { MessageBox.Show(this, ex.Message); }
                    fill(false);
                }
            });
            Btn(p, "Разрешить / запретить ученикам", 492, 400, 300, false, delegate
            {
                if (list.SelectedItems.Count == 0) return;
                string ssid = (string)list.SelectedItems[0].Tag;
                if (cfg.Wifi.AllowedSsids.Contains(ssid)) cfg.Wifi.AllowedSsids.Remove(ssid); else cfg.Wifi.AllowedSsids.Add(ssid);
                try { cfg.Save(); } catch (Exception ex) { MessageBox.Show(this, ex.Message); }
                fill(false);
            });
            Btn(p, "Удалить сохранённую сеть", 0, 450, 260, false, delegate
            {
                if (list.SelectedItems.Count == 0) return;
                string ssid = (string)list.SelectedItems[0].Tag;
                if (MessageBox.Show(this, "Удалить сеть «" + ssid + "» из Windows?", "Wi-Fi", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                Wifi.DeleteProfile(ssid);
                cfg.Wifi.AllowedSsids.Remove(ssid);
                try { cfg.Save(); } catch { }
                fill(false);
            });

            CheckBox canConnect = Chk(p, "Ученики могут переключаться между разрешёнными сетями", 0, 506, cfg.Wifi.StudentCanConnect);
            CheckBox enforce = Chk(p, "Отключать компьютер от сетей, которых нет в списке (если список не пуст)", 0, 534, cfg.Wifi.Enforce);
            Btn(p, "Сохранить", 0, 572, 200, true, delegate
            {
                cfg.Wifi.StudentCanConnect = canConnect.Checked;
                cfg.Wifi.Enforce = enforce.Checked;
                SaveConfig();
            });
            fill(true);
            return p;
        }

        // ---------------------------------------------------------------- settings

        private Control BuildSettings()
        {
            Panel p = new Panel();
            p.AutoScroll = true;
            int y = 0;
            Lbl(p, "Заголовок лаунчера", 0, y, 300, true); Lbl(p, "Подзаголовок", 330, y, 300, true); y += 24;
            TextBox title = Txt(p, 0, y, 310, cfg.Title);
            TextBox sub = Txt(p, 330, y, 310, cfg.Subtitle); y += 42;

            Lbl(p, "Горячая клавиша админа (нажмите комбинацию в поле)", 0, y, 400, true);
            Lbl(p, "Удерживать, мс", 430, y, 200, true); Lbl(p, "Админ-режим, мин", 580, y, 200, true); y += 24;
            TextBox hot = Txt(p, 0, y, 410, cfg.AdminHotkey);
            hot.ReadOnly = true;
            hot.KeyDown += delegate (object s, KeyEventArgs e)
            {
                e.SuppressKeyPress = true;
                Keys k = e.KeyCode;
                if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.None) return;
                List<string> parts = new List<string>();
                if (e.Control) parts.Add("Ctrl");
                if (e.Shift) parts.Add("Shift");
                if (e.Alt) parts.Add("Alt");
                if (parts.Count < 2) { MessageBox.Show(this, "Нужно минимум два модификатора (Ctrl, Shift, Alt) и ещё одна клавиша."); return; }
                parts.Add(k.ToString());
                hot.Text = string.Join("+", parts);
            };
            NumericUpDown hold = new NumericUpDown();
            hold.SetBounds(430, y, 130, 28); hold.Minimum = 500; hold.Maximum = 5000; hold.Increment = 100; hold.Value = Math.Max(500, Math.Min(5000, cfg.AdminHotkeyHoldMs));
            p.Controls.Add(hold);
            NumericUpDown mins = new NumericUpDown();
            mins.SetBounds(580, y, 100, 28); mins.Minimum = 1; mins.Maximum = 480; mins.Value = Math.Max(1, Math.Min(480, cfg.AdminModeMinutes));
            p.Controls.Add(mins);
            y += 48;

            CheckBox shut = Chk(p, "Ученик может выключать компьютер", 0, y, cfg.AllowStudentShutdown); y += 28;
            CheckBox rest = Chk(p, "Ученик может перезагружать компьютер", 0, y, cfg.AllowStudentRestart); y += 28;
            CheckBox del = Chk(p, "Ученик может удалять свои файлы (в корзину)", 0, y, cfg.StudentCanDelete); y += 28;
            CheckBox minim = Chk(p, "Запретить сворачивание окон", 0, y, cfg.BlockMinimize); y += 28;
            CheckBox bad = Chk(p, "Закрывать окна с запрещёнными словами", 0, y, cfg.CloseBadWindows); y += 28;
            CheckBox dl = Chk(p, "Удалять скачанные установщики и архивы", 0, y, cfg.DeleteForbiddenFiles); y += 40;

            Lbl(p, "Встроенный браузер и реклама", 0, y, 400, true); y += 26;
            CheckBox bOnly = Chk(p, "Ученики выходят в интернет только через встроенный браузер (Chrome, Edge, Firefox закрываются)", 0, y, cfg.Browser.BuiltInOnly); y += 28;
            CheckBox bBlur = Chk(p, "Размывать всю рекламу на сайтах (ученик не может отключить)", 0, y, cfg.Browser.AdBlur); y += 28;
            CheckBox bAds = Chk(p, "Блокировать рекламные сети (кроме YouTube, RuTube и VK Видео)", 0, y, cfg.Browser.BlockAdNetworks); y += 28;
            CheckBox bDl = Chk(p, "Разрешить скачивание файлов во встроенном браузере", 0, y, cfg.Browser.AllowDownloads); y += 28;
            CheckBox ownDlg = Chk(p, "Свои окна «Открыть» и «Сохранить как» вместо стандартных (только нужные папки и учебные файлы)", 0, y, cfg.OwnFileDialogs); y += 28;
            CheckBox gesture = Chk(p, "Терминал админа открывается и по 7 быстрым нажатиям на часы", 0, y, cfg.AdminClickGesture); y += 28;
            CheckBox anim = Chk(p, "Плавные анимации (сами отключаются, если в Windows выключены эффекты, и в удалённом сеансе)", 0, y, cfg.Animations); y += 28;
            Lbl(p, "Производительность", 0, y, 300, true); y += 26;
            CheckBox perfAuto = Chk(p, "Авто — на слабом ПК сам включает лёгкий режим", 0, y, string.IsNullOrEmpty(cfg.Performance) || cfg.Performance == "auto"); y += 28;
            CheckBox perfLite = Chk(p, "Лёгкий — без теней, свечений и плавных анимаций (только оформление, защита не меняется)", 0, y, cfg.Performance == "lite"); y += 28;
            CheckBox perfFull = Chk(p, "Полный — все эффекты, даже на слабом ПК", 0, y, cfg.Performance == "full"); y += 28;
            bool weakNow = Motion.WeakPc;
            string perfWhy = Motion.Lite ? (weakNow ? "ПК слабый: 2 ядра или меньше, либо меньше 3,5 ГБ памяти" : "включён вручную или отключены эффекты Windows") : "тени и анимации включены";
            Lbl(p, "Сейчас действует: " + (Motion.Lite ? "лёгкий" : "полный") + " (" + perfWhy + "). Выбор вступает в силу сразу после «Сохранить».", 0, y, 900, true); y += 34;
            EventHandler onPerf = delegate (object so, EventArgs ev)
            {
                CheckBox box = so as CheckBox;
                if (box == null || !box.Checked) return;
                if (box != perfAuto) perfAuto.Checked = false;
                if (box != perfLite) perfLite.Checked = false;
                if (box != perfFull) perfFull.Checked = false;
            };
            perfAuto.CheckedChanged += onPerf; perfLite.CheckedChanged += onPerf; perfFull.CheckedChanged += onPerf;
            CheckBox joke = Chk(p, "Шутливые сообщения, когда ученик делает запрещённое (выключите, чтобы показывались обычные фразы)", 0, y, cfg.SarcasticMessages); y += 28;
            CheckBox intro = Chk(p, "Заставка при запуске лаунчера", 0, y, cfg.Intro); y += 38;
            Btn(p, "Показать пример сообщения", 0, y, 300, false, delegate
            {
                ViolationKind[] kinds = (ViolationKind[])Enum.GetValues(typeof(ViolationKind));
                ViolationKind k = kinds[demoKind++ % kinds.Length];
                string[] details = new string[] { "", "example.com", "setup.exe", "Яндекс Игры", "18+", "program.exe", "script.bat", "C:\\Windows", "Чужая_сеть" };
                Motion.Configure(anim.Checked);
                Ui.Attempts++;
                ViolationForm.Show(k, details[(int)k % details.Length], Sarcasm.Pick(k, Ui.Attempts, joke.Checked), Ui.Attempts);
            });
            y += 56;

            Lbl(p, "Игры", 0, y, 300, true); y += 26;
            CheckBox games = Chk(p, "Разрешить игры: мини-игры на сайтах, игровые лаунчеры и программы (то же, что тумблер на вкладке «Состояние»)", 0, y, cfg.AllowGames); y += 28;
            Lbl(p, "Игровые сайты, которые открываются даже при запрете (по одному в строке: домен или домен/путь), например education.minecraft.net", 0, y, 820, true); y += 24;
            TextBox gameEx = Memo(p, 0, y, 810, 70, string.Join(Environment.NewLine, cfg.GameExceptions.ToArray())); y += 86;

            Lbl(p, "Флешки и внешние диски (раздел «Флешки и диски»)", 0, y, 500, true); y += 26;
            ComboBox usbBox = new ComboBox();
            usbBox.SetBounds(0, y, 420, 28);
            usbBox.DropDownStyle = ComboBoxStyle.DropDownList;
            usbBox.Items.AddRange(UsbModeItem.All());
            usbBox.SelectedItem = UsbModeItem.Find(cfg.UsbMode);
            if (usbBox.SelectedIndex < 0) usbBox.SelectedIndex = 1;
            p.Controls.Add(usbBox);
            y += 36;
            Label usbNote = Lbl(p, "Ученик видит на флешке только папки и учебные файлы: документы, таблицы, презентации, картинки, музыку, видео, код, скетчи, "
                + "3D-модели и проекты LEGO EV3, SPIKE и других роботов. Установочные файлы (exe, msi, скрипты, ярлыки) скрыты, а запускать что-либо с флешки Windows не даёт.", 0, y, 830, true);
            usbNote.AutoSize = false; usbNote.Height = 44; y += 48;
            Lbl(p, "Ещё разрешённые типы файлов (через пробел), например .mpd .xyz. Установочные типы добавить нельзя.", 0, y, 830, true); y += 24;
            TextBox extBox = Txt(p, 0, y, 810, string.Join(" ", cfg.AllowedExtensions.ToArray())); y += 44;

            Lbl(p, "Разделы лаунчера", 0, y, 300, true); y += 26;
            string[][] secs = new string[][] {
                new string[] { "home", "Главная" }, new string[] { "apps", "Программы" }, new string[] { "docs", "Документы" },
                new string[] { "media", "Фото, видео, музыка" }, new string[] { "files", "Мои файлы" }, new string[] { "usb", "Флешки и диски" }, new string[] { "web", "Интернет" },
                new string[] { "system", "Компьютер" }
            };
            List<CheckBox> secBoxes = new List<CheckBox>();
            int x = 0;
            foreach (string[] s in secs)
            {
                CheckBox c = Chk(p, s[1], x, y, cfg.SectionEnabled(s[0]));
                c.Tag = s[0];
                secBoxes.Add(c);
                x += 150;
                if (x > 700) { x = 0; y += 28; }
            }
            y += 44;

            Lbl(p, "Полезные сайты (Название | адрес)", 0, y, 400, true);
            Lbl(p, "Звонки (08:30-09:15 | Урок 1)", 430, y, 400, true); y += 24;
            TextBox links = Memo(p, 0, y, 410, 130, LinksText());
            TextBox bells = Memo(p, 430, y, 380, 130, BellsText()); y += 142;

            Lbl(p, "Общие папки для учеников (Название | путь | ro — только чтение)", 0, y, 600, true); y += 24;
            TextBox shared = Memo(p, 0, y, 810, 80, SharedText()); y += 96;

            Btn(p, "Сохранить", 0, y, 200, true, delegate
            {
                cfg.Title = title.Text;
                cfg.Subtitle = sub.Text;
                cfg.AdminHotkey = hot.Text;
                cfg.AdminHotkeyHoldMs = (int)hold.Value;
                cfg.AdminModeMinutes = (int)mins.Value;
                cfg.AllowStudentShutdown = shut.Checked;
                cfg.AllowStudentRestart = rest.Checked;
                cfg.StudentCanDelete = del.Checked;
                cfg.BlockMinimize = minim.Checked;
                cfg.CloseBadWindows = bad.Checked;
                cfg.DeleteForbiddenFiles = dl.Checked;
                cfg.Browser.BuiltInOnly = bOnly.Checked;
                cfg.Browser.AdBlur = bBlur.Checked;
                cfg.Browser.BlockAdNetworks = bAds.Checked;
                cfg.Browser.AllowDownloads = bDl.Checked;
                cfg.OwnFileDialogs = ownDlg.Checked;
                cfg.AdminClickGesture = gesture.Checked;
                cfg.Animations = anim.Checked;
                cfg.Performance = perfAuto.Checked ? "auto" : perfLite.Checked ? "lite" : "full";
                cfg.SarcasticMessages = joke.Checked;
                cfg.Intro = intro.Checked;
                Motion.ConfigureFrom(cfg);
                Ui.Sarcastic = cfg.SarcasticMessages;
                cfg.UsbMode = ((UsbModeItem)usbBox.SelectedItem).Value;
                List<string> rejected = new List<string>();
                cfg.AllowedExtensions = new List<string>();
                foreach (string raw in extBox.Text.Split(new char[] { ' ', ',', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string e = FileFilter.Normalize(raw);
                    if (e.Length == 0 || FileFilter.IsNever(e)) rejected.Add(raw);
                    else if (!cfg.AllowedExtensions.Contains(e)) cfg.AllowedExtensions.Add(e);
                }
                if (rejected.Count > 0)
                    MessageBox.Show(this, "Эти типы не добавлены (установочные или записаны неверно): " + string.Join(" ", rejected.ToArray()), "Типы файлов");
                bool gamesChanged = cfg.AllowGames != games.Checked;
                List<string> exBefore = new List<string>(cfg.GameExceptions);
                cfg.AllowGames = games.Checked;
                cfg.GameExceptions = new List<string>();
                foreach (string line in Lines(gameEx.Text)) if (line.Trim().Length > 0) cfg.GameExceptions.Add(line.Trim());
                bool exChanged = string.Join("\n", exBefore.ToArray()) != string.Join("\n", cfg.GameExceptions.ToArray());
                cfg.Sections.Clear();
                foreach (CheckBox c in secBoxes) if (c.Checked) cfg.Sections.Add((string)c.Tag);
                if (cfg.Sections.Count == 0) cfg.Sections.Add("home");
                ParseLinks(links.Text);
                ParseBells(bells.Text);
                ParseShared(shared.Text);
                SaveConfig();
                if (gamesChanged || exChanged) RefreshBrowserPolicies(cfg.AllowGames ? "Игры разрешены" : "Игры запрещены");
            });
            Btn(p, "Сменить код администратора…", 216, y, 300, false, delegate
            {
                using (SetCodeForm f = new SetCodeForm()) f.ShowDialog(this);
            });
            return p;
        }

        private string LinksText()
        {
            StringBuilder sb = new StringBuilder();
            foreach (LinkItem l in cfg.Links) sb.AppendLine(l.Name + " | " + l.Url);
            return sb.ToString();
        }

        private string BellsText()
        {
            StringBuilder sb = new StringBuilder();
            foreach (BellItem b in cfg.Bells) sb.AppendLine(b.Start + "-" + b.End + " | " + b.Title);
            return sb.ToString();
        }

        private string SharedText()
        {
            StringBuilder sb = new StringBuilder();
            foreach (SharedFolder f in cfg.SharedFolders) sb.AppendLine(f.Name + " | " + f.Path + (f.ReadOnly ? " | ro" : ""));
            return sb.ToString();
        }

        private static string[] Lines(string text)
        {
            return text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private void ParseLinks(string text)
        {
            cfg.Links.Clear();
            foreach (string line in Lines(text))
            {
                string[] parts = line.Split('|');
                if (parts.Length < 2) continue;
                cfg.Links.Add(new LinkItem(parts[0].Trim(), parts[1].Trim()));
            }
        }

        private void ParseBells(string text)
        {
            cfg.Bells.Clear();
            foreach (string line in Lines(text))
            {
                string[] parts = line.Split('|');
                string[] t = parts[0].Split('-');
                if (t.Length != 2) continue;
                cfg.Bells.Add(new BellItem(t[0].Trim(), t[1].Trim(), parts.Length > 1 ? parts[1].Trim() : "Урок"));
            }
        }

        private void ParseShared(string text)
        {
            cfg.SharedFolders.Clear();
            foreach (string line in Lines(text))
            {
                string[] parts = line.Split('|');
                if (parts.Length < 2) continue;
                bool ro = parts.Length > 2 && parts[2].Trim().Equals("ro", StringComparison.OrdinalIgnoreCase);
                cfg.SharedFolders.Add(new SharedFolder(parts[0].Trim(), parts[1].Trim(), ro));
            }
        }

        // ---------------------------------------------------------------- log

        /// <summary>Сеть SchoolShield: консоль компьютеров в сети (та же, что --netconsole), встроенная в панель.</summary>
        private Control BuildNet()
        {
            Panel p = new Panel();
            NetConsoleForm inner = new NetConsoleForm(true);
            inner.TopLevel = false;
            inner.FormBorderStyle = FormBorderStyle.None;
            inner.Dock = DockStyle.Fill;
            p.Controls.Add(inner);
            inner.Show();
            return p;
        }

        private Control BuildLog()
        {
            Panel p = new Panel();
            TextBox box = Memo(p, 0, 0, 840, 560, Log.Tail(400));
            box.ReadOnly = true;
            box.Parent.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;   // the frame around the box grows with the window
            Button b1 = Btn(p, "Обновить", 0, 576, 180, true, delegate { box.Text = Log.Tail(400).Replace("\r\n", "\n").Replace("\n", Environment.NewLine); box.SelectionStart = box.TextLength; box.ScrollToCaret(); });
            b1.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            Button b2 = Btn(p, "Открыть папку журналов", 196, 576, 280, false, delegate
            {
                try { Process.Start(Path.Combine(Config.DataDir, "logs")); } catch { }
            });
            b2.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
            return p;
        }

        // ---------------------------------------------------------------- about

        private Control BuildAbout()
        {
            Panel p = new Panel();
            Label t = new Label();
            t.Text = "SchoolShield";
            t.Font = Theme.UiFont(28, FontStyle.Bold);
            t.ForeColor = Theme.Accent;
            t.SetBounds(0, 0, 800, 56);
            p.Controls.Add(t);
            int y = 70;
            foreach (string line in cfg.IsTeacher() ? new string[] {
                "Версия " + AppInfo.VersionString + "  •  редакция «Учитель»",
                "Автор: " + Release.Author,
                "Windows остаётся обычной: можно устанавливать программы, пользоваться всем компьютером.",
                "Закрывается только материал 18+ (порно, эротика): фильтры сайтов и DNS, ИИ-фильтр экрана.",
                "",
                "Исходный код и релизы: " + Release.SiteUrl,
                "Лицензия: MIT. ИИ-модель: Yahoo open_nsfw (BSD-2-Clause). ONNX Runtime: MIT.",
                "Подробности — в файлах LICENSE и THIRD_PARTY_NOTICES.txt рядом с программой."
            } : new string[] {
                "Версия " + AppInfo.VersionString,
                "Автор: " + Release.Author,
                "Защита школьного компьютера с Windows 10: лаунчер-оболочка, запрет установки ПО,",
                "фильтры сайтов и DNS, локальный ИИ-фильтр изображений, обновления из GitHub.",
                "",
                "Исходный код и релизы: " + Release.SiteUrl,
                "Лицензия: MIT. ИИ-модель: Yahoo open_nsfw (BSD-2-Clause). ONNX Runtime: MIT.",
                "Подробности — в файлах LICENSE и THIRD_PARTY_NOTICES.txt рядом с программой."
            })
            {
                Lbl(p, line, 0, y, 900, false);
                y += 28;
            }
            Btn(p, "Открыть страницу проекта", 0, y + 16, 300, false, delegate
            {
                try { Process.Start(Release.SiteUrl); } catch { }
            });
            return p;
        }
    }

    /// <summary>Network name, password and security type for a new Wi-Fi profile.</summary>
    internal sealed class WifiAddDialog : Form
    {
        private readonly TextBox ssid = new TextBox();
        private readonly TextBox pass = new TextBox();
        private readonly ComboBox sec = new ComboBox();

        public string Ssid { get { return ssid.Text.Trim(); } }
        public string Password { get { return pass.Text; } }
        public string Security { get { return (string)sec.SelectedItem; } }

        public WifiAddDialog(string suggested)
        {
            Text = "Сеть Wi-Fi";
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(420, 260);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10.5f);

            Label l1 = new Label(); l1.Text = "Название сети (SSID)"; l1.SetBounds(16, 14, 380, 22); l1.ForeColor = Theme.Muted;
            ssid.SetBounds(16, 38, 388, 28); ssid.Text = suggested ?? "";
            Label l2 = new Label(); l2.Text = "Пароль"; l2.SetBounds(16, 74, 380, 22); l2.ForeColor = Theme.Muted;
            pass.SetBounds(16, 98, 388, 28); pass.UseSystemPasswordChar = true;
            Label l3 = new Label(); l3.Text = "Защита"; l3.SetBounds(16, 134, 380, 22); l3.ForeColor = Theme.Muted;
            sec.SetBounds(16, 158, 388, 28); sec.DropDownStyle = ComboBoxStyle.DropDownList;
            sec.Items.AddRange(new object[] { "WPA2", "WPA3", "Open" }); sec.SelectedIndex = 0;
            foreach (TextBox t in new TextBox[] { ssid, pass }) { t.BackColor = Theme.Card; t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.FixedSingle; }

            Button ok = UiKit.Accent("Сохранить", delegate { });
            ok.AutoSize = false; ok.SetBounds(16, 206, 190, 40);
            ok.Click += delegate
            {
                if (Ssid.Length == 0 || (Security != "Open" && Password.Length < 8)) { MessageBox.Show(this, "Укажите название сети и пароль (не короче 8 символов).", "Wi-Fi"); return; }
                DialogResult = DialogResult.OK;
                Close();
            };
            Button cancel = UiKit.Flat("Отмена", delegate { DialogResult = DialogResult.Cancel; Close(); });
            cancel.AutoSize = false; cancel.SetBounds(214, 206, 190, 40);
            Controls.AddRange(new Control[] { l1, ssid, l2, pass, l3, sec, ok, cancel });
            CancelButton = cancel;
        }
    }
}
