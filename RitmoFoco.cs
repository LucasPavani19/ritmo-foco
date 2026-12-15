using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: AssemblyTitle("Ritmo Foco")]
[assembly: AssemblyProduct("Ritmo Foco")]
[assembly: AssemblyVersion("2.1.11.0")]
[assembly: AssemblyInformationalVersion("0.2.1-beta.3")]

namespace RitmoFoco {
    internal enum SiteAction { Start, TestBlock, Add, Extend, Stop }
    internal class Session {
        public string Id;
        public DateTime End;
        public bool OpenEnded { get { return End == DateTime.MaxValue; } }
        public string[] Sites;
        public int ExtensionMinutes;
        internal static readonly string HostsPath = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");

        public static Session Read() {
            string path = HostsPath;
            FileStream stream;
            try { stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (FileNotFoundException) { return null; }
            using (stream)
            using (var reader = new StreamReader(stream)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    var match = Regex.Match(line, @"^# RitmoFoco-v1 ([0-9a-f]{32}) ([0-9]+) ([a-z0-9.,-]+)$");
                    if (match.Success) return new Session { Id = match.Groups[1].Value,
                        End = new DateTime(long.Parse(match.Groups[2].Value), DateTimeKind.Utc),
                        Sites = match.Groups[3].Value.Split(',') };
                }
            }
            return null;
        }

        public static string[] Domains(string input) {
            var result = new List<string>();
            foreach (string item in Regex.Split(input.Trim(), @"[\s,;]+")) {
                string value = item.TrimEnd('.');
                if (value.Length == 0) continue;
                try { value = new IdnMapping().GetAscii(value).ToLowerInvariant(); }
                catch (ArgumentException) { throw new FormatException("Domínio inválido: " + item); }
                if (value.Length > 253 || !Regex.IsMatch(value, @"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?$"))
                    throw new FormatException("Digite apenas o domínio, por exemplo youtube.com. Revise: " + item);
                if (!result.Contains(value)) result.Add(value);
            }
            if (result.Count == 0 || result.Count > 50 || string.Join(",", result).Length > 2000)
                throw new FormatException("Informe de 1 a 50 domínios, com até 2.000 caracteres no total.");
            return result.ToArray();
        }

        public static string[] DomainLines(string input) {
            var lines = Regex.Split(input, @"\r\n|\r|\n");
            for (int i = 0; i < lines.Length; i++) {
                if (Regex.IsMatch(lines[i].Trim(), @"[\s,;]"))
                    throw new FormatException("Na linha " + (i + 1) + ", use apenas um domínio. Pressione Enter para escrever o próximo.");
            }
            return Domains(input);
        }

        public static string[] Expand(string[] domains) {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string domain in domains) {
                string root = domain.StartsWith("www.", StringComparison.Ordinal) ? domain.Substring(4) : domain;
                names.Add(root);
                if (root.Length <= 249) names.Add("www." + root);
                if (root == "youtube.com" || root == "youtu.be")
                    names.UnionWith(new[] {"youtube.com","www.youtube.com","youtu.be","www.youtu.be","m.youtube.com","music.youtube.com","youtube-nocookie.com","www.youtube-nocookie.com"});
            }
            return names.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }

        internal static int ConfirmStop(Session current, string id, DateTime now, Func<bool> confirm) {
            if (current == null || current.Id != id) return 14;
            return current.End <= now || confirm() ? 0 : 15;
        }

        public static int RecoverExpired() {
            var current = Read();
            if (current == null || current.End > DateTime.UtcNow) return 0;
            int result = Change(new[] {"--recuperar",current.Id});
            return result == 14 ? 0 : result;
        }

        public static int Change(string[] args, IWin32Window owner = null) {
            if (args.Length < 2 || !Regex.IsMatch(args[1], @"\A[a-f0-9]{32}\z")) return 10;
            bool start = args[0] == "--iniciar";
            bool trial = args[0] == "--testar" && args.Length == 3;
            bool add = args[0] == "--adicionar";
            bool extend = args[0] == "--estender";
            bool recover = args[0] == "--recuperar" && args.Length == 2;
            string id = args[1];
            string script = Path.Combine(Environment.SystemDirectory, @"drivers\etc\RitmoFoco-" + id + ".ps1");
            string options;
            string originalScript = script;
            if (trial) {
                string[] sites = Domains(args[2]);
                if (sites.Length != 1) return 10;
                options = " -operation probe -siteCsv " + sites[0] + " -hostCsv " + string.Join(",",Expand(sites));
            } else if (recover) {
                script = Path.Combine(Path.GetDirectoryName(script), "RitmoFoco-recovery-" + Guid.NewGuid().ToString("N") + ".ps1");
                options = " -operation expire";
            } else if ((start && args.Length == 4) || ((add || extend) && args.Length == 3)) {
                if (start) {
                    long ticks = long.Parse(args[2], CultureInfo.InvariantCulture);
                    DateTime end = new DateTime(ticks, DateTimeKind.Utc);
                    if (end != DateTime.MaxValue && (end <= DateTime.UtcNow || end > DateTime.UtcNow.AddDays(1))) return 14;
                    options = " -operation start -until " + ticks.ToString(CultureInfo.InvariantCulture);
                } else {
                    // Older sessions keep their original scheduled cleanup script.
                    script = Path.Combine(Path.GetDirectoryName(script), "RitmoFoco-update-" + Guid.NewGuid().ToString("N") + ".ps1");
                    options = " -operation add";
                }
                if (extend) {
                    int extra;
                    if (!int.TryParse(args[2], out extra) || (extra != 5 && extra != 10 && extra != 15)) return 10;
                    options = " -operation extend -until " + extra.ToString(CultureInfo.InvariantCulture);
                } else {
                    string[] sites = Domains(args[args.Length-1]);
                    options += " -siteCsv " + string.Join(",", sites) + " -hostCsv " + string.Join(",", Expand(sites));
                }
            } else if (!start && args[0] == "--liberar" && args.Length == 2) {
                var current = Read();
                int decision = ConfirmStop(current,id,DateTime.UtcNow,delegate {
                    if (owner == null) return false;
                    using (var challenge = new Challenge())
                        return challenge.ShowForSession(owner,id,Read);
                });
                if (decision != 0) return decision;
                // Expired requests still use the expiry path and recheck the deadline under the hosts lock.
                if (current.End <= DateTime.UtcNow) return RecoverExpired();
                // A previous version's scheduled script may have disappeared.
                // Always use this installed build's embedded copy for release.
                script = Path.Combine(Path.GetDirectoryName(script),"RitmoFoco-update-" + Guid.NewGuid().ToString("N") + ".ps1");
                options = " -operation stop";
            } else return 10;
            using (var output = new FileStream(script, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("Session.ps1"))
                resource.CopyTo(output);
            var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            // The scheduler runs only this local script in the administrator-owned system directory.
            var info = new ProcessStartInfo(shell, "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"" + script
                + "\" -sessionId " + id + options) {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
                };
            info.EnvironmentVariables["PSModulePath"] = Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\Modules");
            int code;
            try { using (Process p = Process.Start(info)) { p.WaitForExit(); code = p.ExitCode; } }
            catch { if (start) File.Delete(script); throw; }
            finally { if (!start && !trial) File.Delete(script); }
            if ((recover || args[0] == "--liberar") && code == 0) {
                var current = Read();
                if (current == null || current.Id != id) File.Delete(originalScript);
            }
            if (start && code != 0) {
                var remaining = Read();
                if (remaining == null || remaining.Id != id) File.Delete(script);
            }
            return code;
        }
    }
    internal class TypingPad : Control {
        public const string Passage = "Eu reservei este tempo para algo que escolhi fazer. Agora senti vontade de abrir outro site e decidi parar por um instante antes de seguir esse impulso. Posso voltar à minha tarefa e dar um passo pequeno, mesmo que seja apenas escrever a próxima linha ou terminar de ler esta página. O site vai continuar disponível quando o tempo acabar. Se eu terminar de digitar este texto e confirmar a liberação, vou encerrar a sessão mais cedo. Estou fazendo essa escolha com calma e assumo a responsabilidade pelo que farei com os próximos minutos do meu dia.";
        public int Position { get; private set; }
        public bool Miss { get; private set; }
        public event EventHandler Advanced;
        public TypingPad() {
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            TabStop = true; BackColor = UI.Surface; ForeColor = UI.Ink; AccessibleName = "Digitar o texto de liberação"; AccessibleRole = AccessibleRole.Text;
        }
        public void Type(char key) {
            if (key == '\b') { Position = Math.Max(0, Position - 1); Miss = false; }
            else if (!char.IsControl(key) && Position < Passage.Length) {
                Miss = key != Passage[Position];
                if (!Miss) Position++;
            } else return;
            Invalidate();
            if (Advanced != null) Advanced(this, EventArgs.Empty);
        }
        protected override void OnKeyPress(KeyPressEventArgs e) {
            if ((ModifierKeys & (Keys.Control | Keys.Alt)) == Keys.None) Type(e.KeyChar);
            e.Handled = true;
        }
        protected override bool IsInputKey(Keys keyData) {
            return (keyData & Keys.KeyCode) == Keys.Space || base.IsInputKey(keyData);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys) {
            if (keys == (Keys.Control | Keys.V) || keys == (Keys.Shift | Keys.Insert)) return true;
            return base.ProcessCmdKey(ref msg, keys);
        }
        protected override void WndProc(ref Message msg) {
            const int WmPaste = 0x0302, WmContextMenu = 0x007B;
            if (msg.Msg == WmPaste || msg.Msg == WmContextMenu) return;
            base.WndProc(ref msg);
        }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) {
            var box = ClientRectangle; box.Inflate(-10,-2);
            string tail = Passage.Substring(0, Position);
            if (tail.Length > 48) tail = "…" + tail.Substring(tail.Length - 48);
            // Keep the caret out of the text. A trailing typed space gets a visible dot
            // so it remains distinguishable from the caret and from an untyped space.
            if (tail.EndsWith(" ",StringComparison.Ordinal)) tail = tail.Substring(0,tail.Length-1) + "·";
            const TextFormatFlags alignment = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, Position == 0 ? "Digite o trecho acima aqui" : tail, Font, box,
                Position == 0 ? SystemColors.GrayText : ForeColor, alignment);
            if (Focused && tail.Length != 0) {
                var textSize = TextRenderer.MeasureText(e.Graphics,tail,Font,new Size(int.MaxValue,int.MaxValue),alignment);
                int x = Math.Min(box.Right-1,box.Left + textSize.Width + 1);
                int top = box.Top + (box.Height - Font.Height) / 2;
                using (var caret = new Pen(Color.Teal)) e.Graphics.DrawLine(caret,x,top,x,top+Font.Height);
            }
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Focused ? UI.Accent : UI.Border, ButtonBorderStyle.Solid);
        }
    }

    internal class Challenge : Form {
        readonly TypingPad pad = new TypingPad { Dock = DockStyle.Fill };
        public bool Completed { get { return pad.Position == TypingPad.Passage.Length; } }
        internal bool ShowForSession(IWin32Window owner, string id, Func<Session> read) {
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            MinimizeBox = false;
            // Bring only this user-requested modal to the front, never pin it over other apps.
            TopMost = true;
            using (var check = new Timer { Interval = 1000 }) {
                check.Tick += delegate {
                    try {
                        var session = read();
                        if (session == null || session.Id != id || session.End <= DateTime.UtcNow)
                            DialogResult = DialogResult.Cancel;
                    } catch (IOException) { /* Retry on the next tick. */ }
                    catch (ArgumentOutOfRangeException) { DialogResult = DialogResult.Cancel; }
                    catch (OverflowException) { DialogResult = DialogResult.Cancel; }
                    catch (UnauthorizedAccessException) { DialogResult = DialogResult.Cancel; }
                };
                check.Start();
                return ShowDialog(owner) == DialogResult.OK && Completed;
            }
        }

        public Challenge() {
            Icon = UI.AppIcon;
            UI.Window(this,"Liberar sites antes da hora",new Size(680,470),new Size(565,470));
            var table = UI.Grid(); Controls.Add(table);
            UI.Add(table, UI.Title("Encerrar sessão"), 48);
            UI.Add(table, UI.Label("Para confirmar a liberação antecipada, digite o texto abaixo.", 10), 38);
            var sample = new RichTextBox { Text = TypingPad.Passage, ReadOnly = true, DetectUrls = false, TabStop = false,
                BackColor = UI.Surface, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 12), Dock = DockStyle.Fill };
            UI.Add(table, sample, 0);
            UI.Add(table, pad, 43);
            var status = UI.Label("",10); UI.Add(table, status, 34);
            var progressBar = new ProgressBar { Dock = DockStyle.Fill, Maximum = TypingPad.Passage.Length,
                AccessibleName = "Progresso da digitação", Margin = new Padding(3,2,3,6) };
            UI.Add(table,progressBar,14);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var keep = UI.Button("Continuar focando",true); keep.DialogResult = DialogResult.Cancel;
            var release = UI.Button("Encerrar sessão"); release.Enabled = false; release.DialogResult = DialogResult.OK;
            actions.Controls.Add(keep); actions.Controls.Add(release); UI.AddActionRow(table, actions);
            AcceptButton = CancelButton = keep;
            Action refresh = delegate {
                int n = pad.Position;
                sample.SelectAll(); sample.SelectionColor = UI.Ink; sample.SelectionBackColor = UI.Surface;
                sample.Select(0,n); sample.SelectionColor = UI.Accent;
                if (n < TypingPad.Passage.Length) { sample.Select(n,1); sample.SelectionBackColor = pad.Miss ? Color.LightSalmon : Color.PaleGreen; }
                sample.ScrollToCaret();
                string progress = n + " de " + TypingPad.Passage.Length + " caracteres";
                string next = n == TypingPad.Passage.Length ? "" : TypingPad.Passage[n] == ' ' ? "Pressione Espaço.   " :
                    "Digite “" + TypingPad.Passage[n] + "”.   ";
                status.Text = next + progress;
                status.AccessibleDescription = status.Text;
                progressBar.Value = n;
                release.Enabled = n == TypingPad.Passage.Length;
                AcceptButton = release.Enabled ? release : keep;
            };
            pad.Advanced += delegate { refresh(); };
            refresh();
            Shown += delegate {
                BeginInvoke(new Action(delegate {
                    if (!Visible || IsDisposed) return;
                    BringToFront();
                    Activate();
                    pad.Focus();
                    TopMost = false;
                }));
            };
        }
    }

    internal sealed class StartConfirmation : Form {
        public StartConfirmation(int? duration, bool pomodoro) {
            UI.Window(this,"Confirmar sessão de foco",new Size(540,305),new Size(465,325));
            var grid = UI.Grid();
            Controls.Add(grid);
            UI.Add(grid,UI.Title("Antes de começar"),48);
            string commitment = !duration.HasValue
                ? "Você está prestes a bloquear os sites sem prazo. O bloqueio continua se fechar o app ou reiniciar o Windows."
                : (pomodoro ? "Este bloco do Pomodoro" : "Esta sessão") + " vai bloquear os sites por " +
                    duration.Value + (duration.Value == 1 ? " minuto" : " minutos") + ", mesmo se você fechar o app.";
            string warning = (duration.HasValue ? "Para liberar antes do fim pelo Ritmo Foco, " : "Para liberar pelo Ritmo Foco, ") +
                "você terá de digitar à mão o texto completo de " + TypingPad.Passage.Length + " caracteres. A colagem está desativada.";
            UI.Add(grid,UI.Label(commitment,10),64);
            UI.Add(grid,UI.Label(warning,11),0);
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var cancel = UI.Button("Voltar");
            cancel.DialogResult = DialogResult.Cancel;
            var confirm = UI.Button("Entendi, iniciar foco",true);
            confirm.DialogResult = DialogResult.OK;
            row.Controls.Add(confirm); row.Controls.Add(cancel); UI.AddActionRow(grid,row);
            AcceptButton = CancelButton = cancel;
            Shown += delegate { cancel.Focus(); };
        }
    }

    internal class AddSites : Form {
        public string[] Domains { get; private set; }
        public AddSites(string[] current, bool editDraft = false) {
            UI.Window(this,editDraft ? "Editar lista de sites" : "Adicionar sites ao foco",new Size(555,380),new Size(540,405));
            var grid = UI.Grid(); Controls.Add(grid);
            UI.Add(grid, UI.Title(editDraft ? "Editar lista de sites" : "Adicionar sites"),48);
            UI.Add(grid, UI.Label("Digite um domínio por linha. Use Enter para passar ao próximo.",10),44);
            var input = new TextBox { Multiline = true, AcceptsReturn = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AccessibleName = "Novos sites, um por linha" };
            if (editDraft) input.Lines = current;
            UI.Input(input);
            UI.Add(grid,input,0);
            var hint = UI.Label("Por exemplo, instagram.com.",10); UI.Add(grid,hint,48);
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var confirm = UI.Button(editDraft ? "Salvar lista" : "Bloquear sites",true); var cancel = UI.Button("Cancelar");
            cancel.DialogResult = DialogResult.Cancel; CancelButton = cancel;
            row.Controls.Add(confirm); row.Controls.Add(cancel); UI.AddActionRow(grid,row);
            confirm.Click += delegate {
                try {
                    if (editDraft) {
                        Domains = string.IsNullOrWhiteSpace(input.Text) ? new string[0] : Session.DomainLines(input.Text);
                        DialogResult = DialogResult.OK;
                        return;
                    }
                    Domains = Session.DomainLines(input.Text).Except(current,StringComparer.Ordinal).ToArray();
                    if (Domains.Length == 0) throw new FormatException("Todos esses sites já estão bloqueados.");
                    Session.Domains(string.Join(",", current.Concat(Domains)));
                    DialogResult = DialogResult.OK;
                } catch (FormatException ex) { hint.Text = ex.Message; hint.ForeColor = Color.Maroon; input.Focus(); }
            };
            Shown += delegate { input.Focus(); };
        }
    }

    internal static class UI {
        public static readonly Icon AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        public static readonly Color Canvas = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(244,247,246);
        public static readonly Color Surface = SystemInformation.HighContrast ? SystemColors.Window : Color.White;
        public static readonly Color Ink = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(25,46,43);
        public static readonly Color Muted = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(76,100,94);
        public static readonly Color Accent = SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(10,94,82);
        public static readonly Color Border = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(191,209,203);
        public static readonly Color Hero = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(18,51,47);
        public static readonly Color HeroText = SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(233,251,244);

        public static void Window(Form form, string title, Size size, Size minimum) {
            form.Text = title; form.Icon = AppIcon; form.Font = new Font("Segoe UI",10);
            form.BackColor = Canvas; form.ForeColor = Ink;
            form.StartPosition = FormStartPosition.CenterParent;
            form.ClientSize = size; form.MinimumSize = minimum;
        }
        public static void Input(TextBoxBase input) {
            input.BackColor = Surface; input.ForeColor = Ink; input.BorderStyle = BorderStyle.FixedSingle;
        }
        public static TableLayoutPanel Grid() { return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(24), BackColor = Canvas }; }
        public static void Add(TableLayoutPanel grid, Control c, int height) {
            int row = grid.RowCount++; grid.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,height));
            grid.Controls.Add(c,0,row);
        }
        // Linhas com botões devem usar AddActionRow. Uma altura fixa pode cortar o rodapé
        // do botão porque o WinForms soma fonte, Padding e margens, inclusive com escala
        // de tela. Ao exibir uma linha escondida, restaure SizeType.AutoSize.
        // CheckActionRows verifica os diálogos e a tela principal no tamanho mínimo.
        public static void AddActionRow(TableLayoutPanel grid, FlowLayoutPanel actions) {
            actions.AutoSize = true;
            actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actions.WrapContents = false;
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(actions,0,row);
        }
        public static Label Label(string text, float size) { return new Label { Text = text, Font = new Font("Segoe UI",size), ForeColor = Ink, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }; }
        public static Label Title(string text) {
            var title = Label(text,21);
            title.Font = new Font("Segoe UI Semibold",21);
            return title;
        }
        public static Button Button(string text, bool primary = false) {
            var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12,5,12,5), UseVisualStyleBackColor = true };
            if (primary) button.EnabledChanged += delegate { StyleAction(button,true); };
            StyleAction(button,primary);
            return button;
        }
        public static void StyleAction(Button button, bool primary) {
            if (SystemInformation.HighContrast) return;
            primary = primary && button.Enabled;
            button.FlatStyle = FlatStyle.Flat; button.UseVisualStyleBackColor = false;
            button.FlatAppearance.BorderColor = primary ? Accent : Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(8,76,66) : Color.FromArgb(227,239,234);
            button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(7,64,56) : Color.FromArgb(212,232,223);
            button.BackColor = primary ? Accent : Surface;
            button.ForeColor = primary ? Color.White : Ink;
        }
        public static void SetActionRowVisible(FlowLayoutPanel row, bool visible) {
            row.Visible = visible;
            var grid = (TableLayoutPanel)row.Parent;
            var style = grid.RowStyles[grid.GetRow(row)];
            style.SizeType = visible ? SizeType.AutoSize : SizeType.Absolute;
            if (!visible) style.Height = 0;
        }
    }

    internal class Dashboard : Form {
        readonly TextBox sites = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AccessibleName = "Domínios a bloquear" };
        enum FocusMode { Single, Pomodoro, Unlimited }
        FocusMode mode;
        readonly FlowLayoutPanel modeRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, BackColor = Color.Transparent };
        readonly FlowLayoutPanel duration = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0,2,0,2) };
        readonly FlowLayoutPanel siteActions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        readonly ListBox siteList = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34, AccessibleName = "Sites da sessão" };
        readonly Button editSites = UI.Button("Editar lista…");
        internal TableLayoutPanel SessionGrid { get; private set; }
        internal Button MixerButton { get; private set; }
        AmbientSounds soundsWindow;
        readonly Button ambientToggle = UI.Button("Pausar som");
        bool retryRead;
        bool initialSessionRead;
        string resumedSessionId;
        readonly NumericUpDown minutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = 45, AccessibleName = "Duração em minutos" };
        readonly Label minutesLabel = new Label { Text = "Duração (min)", AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(0,4,8,4) };
        readonly Button startSingle = UI.Button("Iniciar foco avulso",true);
        readonly Button action = UI.Button("Encerrar foco antes do fim…");
        readonly Button add = UI.Button("Adicionar sites…");
        readonly Button trialButton = UI.Button("Testar bloqueio…");
        readonly Button floatingToggle = UI.Button("Ocultar cronômetro");
        readonly Label listLabel = UI.Label("",10);
        readonly Label heading = UI.Title("Preparar sessão");
        readonly Label countdown = UI.Label("",42);
        readonly Label clockDetail = UI.Label("",11);
        readonly TableLayoutPanel hero = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20,4,20,6), Margin = new Padding(3,3,3,8) };
        readonly FlowLayoutPanel extensions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        readonly FlowLayoutPanel profileRow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        readonly ComboBox profilePicker = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, AccessibleName = "Perfil de foco" };
        readonly ProfileStore profiles;
        readonly FocusStatsStore stats;
        string manualSites;
        decimal manualMinutes = 45;
        string sessionDraft;
        decimal draftMinutes;
        bool loadingProfiles;
        bool profilesReady;
        readonly Label status = UI.Label("",10);
        readonly Timer timer = new Timer();
        readonly bool persistPreferences;
        FloatingClock floatingClock;
        bool floatingHidden;
        PomodoroCycle pomodoro;
        readonly FocusAudio audio = new FocusAudio();
        readonly TrackBar soundVolume = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, Width = 140, Height = 30, AccessibleName = "Volume geral" };
        readonly Label soundLabel = new Label { Text = "Volume", AutoSize = true, Margin = new Padding(12,9,0,0) };
        string soundPath;
        bool syncingAudio;
        string trackedSessionId;
        DateTime trackedStartUtc;
        int trackedPlannedMinutes;
        string trackedProfileName = "Sessão avulsa";
        bool earlyStopped;
        readonly NotifyIcon trayIcon;
        readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem trayStatus = new ToolStripMenuItem("Ritmo Foco") { Enabled = false };
        readonly ToolStripMenuItem traySoundToggle = new ToolStripMenuItem("Pausar som");
        readonly ToolStripMenuItem trayClockToggle = new ToolStripMenuItem("Ocultar cronômetro");
        bool inTray;
        bool restoring;
        internal bool InTray { get { return inTray; } }
        bool deciding;
        int completedPomodoro;
        Session active;
        bool busy;
        readonly Func<Session,SiteAction,int> apply;
        readonly Func<Session> readSession;
        static readonly string prefs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RitmoFoco","sites.txt");
        public Dashboard(Func<Session,SiteAction,int> apply, Func<Session> readSession = null, ProfileStore profiles = null, FocusStatsStore stats = null) {
            this.apply = apply;
            this.readSession = readSession ?? Session.Read;
            persistPreferences = readSession == null;
            this.profiles = profiles ?? new ProfileStore(Path.Combine(Path.GetDirectoryName(prefs),"profiles.xml"));
            this.stats = stats ?? new FocusStatsStore(persistPreferences ? Path.Combine(Path.GetDirectoryName(prefs),"stats.xml") : null);
            UI.Window(this,"Ritmo Foco · " + Application.ProductVersion,new Size(980,640),new Size(760,665));
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;

            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,191));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            Controls.Add(shell);
            var grid = UI.Grid();
            grid.Padding = new Padding(24,14,24,15);
            grid.Margin = Padding.Empty;
            SessionGrid = grid;

            var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty, Padding = new Padding(13,13,13,12),
                BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(16,62,56) };
            side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var brand = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,39));
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            brand.Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
                Image = UI.AppIcon.ToBitmap(), Margin = new Padding(5,8,6,8) },0,0);
            var brandText = UI.Label("Ritmo Foco",13);
            brandText.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Color.White;
            brandText.Font = new Font("Segoe UI Semibold",13);
            brandText.Margin = new Padding(2,0,0,0);
            brand.Controls.Add(brandText,1,0);
            UI.Add(side,brand,61);
            UI.Add(side,NavButton("Sessão",true,() => {
                siteList.Focus();
            }),43);
            UI.Add(side,NavButton("Perfis",false,ManageProfiles),43);
            MixerButton = NavButton("Sons",false,OpenMixer);
            UI.Add(side,MixerButton,43);
            UI.Add(side,NavButton("Estatísticas",false,() => {
                if (busy || deciding) return;
                using (var dialog = new StatsDialog(this.stats)) dialog.ShowDialog(this);
            }),43);
            UI.Add(side,new Panel(),0);
            ambientToggle.AutoEllipsis = true;
            ambientToggle.AutoSize = false;
            ambientToggle.Dock = DockStyle.Fill;
            ambientToggle.Padding = Padding.Empty;
            ambientToggle.Margin = new Padding(3,4,3,5);
            if (!SystemInformation.HighContrast) {
                ambientToggle.FlatAppearance.BorderSize = 0;
                ambientToggle.FlatAppearance.MouseOverBackColor = Color.FromArgb(53,111,96);
                ambientToggle.BackColor = Color.FromArgb(41,96,85);
                ambientToggle.ForeColor = Color.White;
            }
            UI.Add(side,ambientToggle,43);
            UI.Add(side,NavButton("Privacidade",false,() => {
                if (busy || deciding) return;
                using (var dialog = new Privacidade(Path.GetDirectoryName(prefs), active == null && pomodoro == null))
                    if (dialog.ShowDialog(this) == DialogResult.OK) Close();
            }),43);
            shell.Controls.Add(side,0,0);
            shell.Controls.Add(grid,1,0);

            var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(heading,0,0);
            profileRow.Anchor = AnchorStyles.Right;
            profileRow.Dock = DockStyle.None;
            profileRow.AutoSize = true;
            profileRow.WrapContents = false;
            profileRow.Margin = Padding.Empty;
            profilePicker.Margin = new Padding(3,4,2,4);
            profileRow.Controls.Add(profilePicker);
            top.Controls.Add(profileRow,1,0);
            UI.Add(grid,top,48);

            hero.Margin = new Padding(0,5,0,9);
            hero.Padding = new Padding(21,10,21,9);
            ConfigureHero();
            AddMode("Avulso", FocusMode.Single, true);
            AddMode("Pomodoro", FocusMode.Pomodoro, false);
            AddMode("Sem prazo", FocusMode.Unlimited, false);
            countdown.Font = new Font("Segoe UI Semibold",37);
            countdown.AccessibleName = "Tempo de foco";
            countdown.BackColor = clockDetail.BackColor = Color.Transparent;
            UI.Add(hero,modeRow,43);
            UI.Add(hero,countdown,72);
            UI.Add(hero,clockDetail,32);
            UI.Add(grid,hero,177);
            minutes.Width = 72;
            minutes.Anchor = AnchorStyles.None;
            duration.Controls.Add(minutesLabel);
            duration.Controls.Add(minutes);
            minutes.ValueChanged += delegate { if (active == null && pomodoro == null) UpdateDraftMode(); };
            UI.AddActionRow(grid,duration);

            var listHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0,6,0,0) };
            listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            listHeader.Controls.Add(listLabel,0,0);
            listLabel.Font = new Font("Segoe UI Semibold",11);
            siteActions.AutoSize = true;
            siteActions.Margin = Padding.Empty;
            siteActions.Controls.Add(add);
            siteActions.Controls.Add(editSites);
            listHeader.Controls.Add(siteActions,1,0);
            UI.Add(grid,listHeader,52);

            sites.Text = "youtube.com";
            if (persistPreferences) {
                try { if (File.Exists(prefs)) sites.Text = File.ReadAllText(prefs); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            manualSites = sites.Text;
            sites.Visible = false;
            sites.TabStop = false;
            Controls.Add(sites);
            var listFrame = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0,3,0,5), Padding = new Padding(1),
                BackColor = UI.Border };
            siteList.BackColor = UI.Surface;
            siteList.ForeColor = UI.Ink;
            siteList.DrawItem += DrawSiteItem;
            siteList.DoubleClick += delegate { if (editSites.Enabled && editSites.Visible) EditSiteList(); };
            listFrame.Controls.Add(siteList);
            UI.Add(grid,listFrame,0);
            editSites.Click += delegate { EditSiteList(); };
            RefreshSiteList();

            var soundControls = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            soundLabel.Anchor = soundVolume.Anchor = AnchorStyles.None;
            soundControls.Controls.Add(soundLabel);
            soundControls.Controls.Add(soundVolume);
            UI.AddActionRow(grid,soundControls);
            soundVolume.Scroll += delegate {
                if (syncingAudio) return;
                audio.SetMasterVolume(soundVolume.Value);
                PersistCurrentMix();
            };
            audio.Failed += delegate { status.Text = "O áudio não pôde ser reproduzido. O cronômetro continua ativo."; };
            ambientToggle.Click += delegate {
                if (audio.Playing) audio.Pause();
                else if (audio.Active && audio.HasSound) audio.Play();
                else OpenMixer();
            };
            audio.StateChanged += delegate { UpdateAudioControls(); };
            UpdateAudioControls();
            var trayOpen = new ToolStripMenuItem("Abrir Ritmo Foco");
            trayOpen.Click += delegate { RestoreFromTray(); };
            traySoundToggle.Click += delegate {
                if (!audio.Active || !audio.HasSound) return;
                if (audio.Playing) audio.Pause();
                else audio.Play();
            };
            var trayMixer = new ToolStripMenuItem("Mixer de sons…");
            trayMixer.Click += delegate { OpenMixer(); };
            trayClockToggle.Click += delegate {
                floatingHidden = !floatingHidden;
                UpdateFloatingClock();
                UpdateTrayState();
            };
            var trayExit = new ToolStripMenuItem("Sair");
            trayExit.Click += delegate { RestoreFromTray(); Close(); };
            trayMenu.Items.AddRange(new ToolStripItem[] {
                trayStatus,
                new ToolStripSeparator(),
                trayOpen,
                traySoundToggle,
                trayMixer,
                trayClockToggle,
                new ToolStripSeparator(),
                trayExit
            });
            trayIcon = new NotifyIcon {
                Icon = UI.AppIcon,
                Text = "Ritmo Foco",
                ContextMenuStrip = trayMenu,
                Visible = persistPreferences
            };
            trayIcon.DoubleClick += delegate { RestoreFromTray(); };
            trayIcon.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) RestoreFromTray();
            };
            Resize += delegate {
                if (IsDisposed || Disposing || restoring) return;
                if (WindowState == FormWindowState.Minimized && Visible) MinimizeToTray();
                else if (inTray && WindowState != FormWindowState.Minimized) RestoreFromTray();
            };
            extensions.Controls.Add(new Label { Text = "Estender foco",AutoSize = true, Margin = new Padding(0,10,8,0) });
            foreach (int extra in new[] {5,10,15}) {
                var button = UI.Button("+" + extra + " min");
                button.Click += delegate { Execute(SiteAction.Extend,extra); };
                extensions.Controls.Add(button);
            }
            UI.AddActionRow(grid,extensions);
            status.ForeColor = UI.Muted;
            UI.Add(grid,status,44);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            footer.Controls.Add(startSingle); footer.Controls.Add(action); footer.Controls.Add(floatingToggle); footer.Controls.Add(trialButton);
            startSingle.Click += delegate {
                if (mode == FocusMode.Pomodoro) ConfigurePomodoro();
                else Execute(SiteAction.Start);
            };
            UI.AddActionRow(grid,footer);
            profilePicker.SelectedIndexChanged += delegate { if (!loadingProfiles && active == null) ApplyProfile(); };
            sites.TextChanged += delegate {
                if (active == null && pomodoro == null && profilePicker.SelectedIndex == 0) manualSites = sites.Text;
                RefreshSiteList();
            };
            minutes.ValueChanged += delegate { if (active == null && profilePicker.SelectedIndex == 0) manualMinutes = minutes.Value; };
            action.Click += delegate {
                if (active != null) Execute(SiteAction.Stop);
                else if (pomodoro == null || pomodoro.Phase == PomodoroPhase.Ready) Execute(SiteAction.Start,plan: pomodoro);
            };
            add.Click += delegate { Execute(SiteAction.Add); };
            trialButton.Click += delegate {
                if (busy || active != null) return;
                if (pomodoro != null) { audio.Stop(); pomodoro = null; sites.Text = sessionDraft; Sync(); return; }
                try {
                    using (var preview = new TrialPreview(Session.DomainLines(sites.Text)))
                        if (preview.ShowDialog(this) == DialogResult.OK)
                            Execute(SiteAction.TestBlock, testDomain: preview.SelectedDomain);
                } catch (FormatException e) { MessageBox.Show(this,e.Message,Text); }
            };
            floatingToggle.Click += delegate { floatingHidden = !floatingHidden; UpdateFloatingClock(); };
            timer.Tick += delegate { if ((retryRead || !RefreshClock()) && !busy) Sync(); }; Activated += delegate { if (!busy) Sync(); };
            Shown += delegate { UpdateFloatingClock(); };
            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (args.CloseReason != CloseReason.UserClosing) return;
                if (busy) {
                    args.Cancel = true;
                    System.Media.SystemSounds.Beep.Play();
                    return;
                }
                if (active == null && pomodoro == null) return;
                string message = active == null
                    ? "Fechar encerra o ciclo de Pomodoro. Quer minimizar e continuar?"
                    : active.OpenEnded ? "Os sites continuam bloqueados até você encerrar o foco. Quer minimizar e continuar?"
                    : "Os sites continuam bloqueados até " + active.End.ToLocalTime().ToString("HH:mm") +
                      " mesmo com a janela fechada. Quer minimizar e continuar?";
                var answer = MessageBox.Show(this,message,"Continuar focando?",
                    MessageBoxButtons.YesNoCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button1);
                args.Cancel = answer != DialogResult.No;
                if (answer == DialogResult.Yes) WindowState = FormWindowState.Minimized;
            };
            Disposed += delegate { timer.Dispose(); audio.Dispose(); trayIcon.Visible = false; trayIcon.Dispose(); trayMenu.Dispose(); if (soundsWindow != null) soundsWindow.Dispose(); if (floatingClock != null) floatingClock.Dispose(); };
            Sync();
        }
        void ManageProfiles() {
            if (busy || deciding || active != null || pomodoro != null) return;
            try {
                var selected = profilePicker.SelectedItem as FocusProfile;
                bool wasPlaying = audio.Playing;
                if (wasPlaying) audio.Pause();
                using (var editor = new ProfilesDialog(this.profiles, selected == null ? Guid.Empty : selected.Id, sites.Text, (int)minutes.Value)) {
                    editor.ShowDialog(this);
                    if (editor.ProfilesChanged) ReloadProfiles(editor.SelectedId);
                }
                if (wasPlaying && !audio.Playing && audio.HasSound) audio.Play();
            } catch (Exception ex) { MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        }
        void ConfigurePomodoro() {
            if (busy || active != null || pomodoro != null) return;
            try {
                soundPath = CurrentSoundPath();
                using (var setup = new PomodoroDialog(Session.DomainLines(sites.Text),soundPath)) {
                    if (setup.ShowDialog(this) == DialogResult.OK) Execute(SiteAction.Start,plan: setup.Plan);
                }
            } catch (FormatException e) { MessageBox.Show(this,e.Message,Text); }
        }
        static Button NavButton(string name, bool selected, Action invoke) {
            var button = new Button { Text = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(13,0,0,0), Margin = new Padding(0,2,0,2) };
            if (!SystemInformation.HighContrast) {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = Color.FromArgb(41,96,85);
                button.FlatAppearance.MouseDownBackColor = Color.FromArgb(34,80,71);
                button.BackColor = selected ? Color.FromArgb(41,96,85) : Color.FromArgb(16,62,56);
                button.ForeColor = Color.FromArgb(233,251,244);
            }
            button.Click += delegate { invoke(); };
            return button;
        }

        void ConfigureHero() {
            hero.BackColor = UI.Hero;
            if (!SystemInformation.HighContrast) {
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("serra.png")) {
                    if (resource != null) {
                        using (var illustration = new Bitmap(resource)) hero.BackgroundImage = new Bitmap(illustration);
                        hero.BackgroundImageLayout = ImageLayout.Stretch;
                    }
                }
                hero.SizeChanged += delegate {
                    var bounds = hero.ClientRectangle;
                    const int diameter = 22;
                    if (bounds.Width < diameter || bounds.Height < diameter) return;
                    using (var path = new System.Drawing.Drawing2D.GraphicsPath()) {
                        path.AddArc(bounds.Left,bounds.Top,diameter,diameter,180,90);
                        path.AddArc(bounds.Right-diameter,bounds.Top,diameter,diameter,270,90);
                        path.AddArc(bounds.Right-diameter,bounds.Bottom-diameter,diameter,diameter,0,90);
                        path.AddArc(bounds.Left,bounds.Bottom-diameter,diameter,diameter,90,90);
                        path.CloseFigure();
                        var previous = hero.Region;
                        hero.Region = new Region(path);
                        if (previous != null) previous.Dispose();
                    }
                };
            }
            hero.Disposed += delegate {
                var image = hero.BackgroundImage;
                if (image != null) image.Dispose();
            };
        }

        void SetHeroState(bool running) {
            // The illustration stays visible during focus, so the clock uses the same colors.
            countdown.ForeColor = clockDetail.ForeColor = hero.BackgroundImage == null ? UI.HeroText : UI.Ink;
            modeRow.Visible = !running;
            hero.RowStyles[hero.GetRow(modeRow)].Height = running ? 4 : 43;
            SessionGrid.RowStyles[SessionGrid.GetRow(hero)].Height = running ? 132 : 177;
        }

        void AddMode(string title, FocusMode value, bool selected) {
            var button = new RadioButton { Text = title, Appearance = Appearance.Button, AutoSize = true,
                Checked = selected, Padding = new Padding(9,4,9,4), Margin = new Padding(0,2,6,2),
                TextAlign = ContentAlignment.MiddleCenter, UseVisualStyleBackColor = true };
            if (!SystemInformation.HighContrast) {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.CheckedBackColor = UI.Accent;
                button.FlatAppearance.MouseOverBackColor = Color.FromArgb(208,232,220);
            }
            Action style = delegate {
                if (SystemInformation.HighContrast) return;
                button.ForeColor = button.Checked ? Color.White : UI.Ink;
                button.BackColor = button.Checked ? UI.Accent : Color.FromArgb(246,251,247);
                button.FlatAppearance.MouseOverBackColor = button.Checked ? UI.Accent : Color.FromArgb(208,232,220);
            };
            button.CheckedChanged += delegate {
                style();
                if (!button.Checked) return;
                mode = value;
                UpdateDraftMode();
            };
            style();
            modeRow.Controls.Add(button);
        }

        void UpdateDraftMode() {
            bool preparing = active == null && pomodoro == null;
            UI.SetActionRowVisible(duration,preparing && mode == FocusMode.Single);
            if (!preparing) return;
            switch (mode) {
                case FocusMode.Pomodoro:
                    countdown.Text = "25:00";
                    clockDetail.Text = "4 blocos · 5 min de pausa · ajustável";
                    startSingle.Text = "Configurar Pomodoro…";
                    break;
                case FocusMode.Unlimited:
                    countdown.Text = "Sem prazo";
                    clockDetail.Text = "Encerre quando decidir digitar a frase.";
                    startSingle.Text = "Iniciar sem prazo";
                    break;
                default:
                    var durationValue = TimeSpan.FromMinutes((double)minutes.Value);
                    countdown.Text = durationValue.TotalHours >= 1
                        ? ((int)durationValue.TotalHours).ToString("00") + durationValue.ToString(@"\:mm\:ss")
                        : durationValue.ToString(@"mm\:ss");
                    clockDetail.Text = "Uma sessão · prazo definido por você";
                    startSingle.Text = "Iniciar foco avulso";
                    break;
            }
        }

        void RefreshSiteList() {
            siteList.BeginUpdate();
            try {
                siteList.Items.Clear();
                siteList.Items.AddRange(sites.Lines.Where(site => !string.IsNullOrWhiteSpace(site)).ToArray());
            } finally { siteList.EndUpdate(); }
            UpdateSiteCaption();
        }

        void UpdateSiteCaption() {
            var label = active != null ? "Sites bloqueados" : pomodoro != null ? "Sites do próximo bloco" : "Sites a bloquear";
            listLabel.Text = label + "  ·  " + siteList.Items.Count;
        }

        void EditSiteList() {
            if (busy || deciding || active != null || pomodoro != null) return;
            using (var editor = new AddSites(sites.Lines,true)) {
                if (editor.ShowDialog(this) == DialogResult.OK) sites.Lines = editor.Domains;
            }
        }

        void DrawSiteItem(object sender, DrawItemEventArgs e) {
            if (e.Index < 0 || e.Index >= siteList.Items.Count) return;
            string site = siteList.Items[e.Index].ToString();
            e.DrawBackground();
            bool selected = (e.State & DrawItemState.Selected) != 0;
            if (SystemInformation.HighContrast) {
                TextRenderer.DrawText(e.Graphics,site,e.Font,e.Bounds,selected ? SystemColors.HighlightText : SystemColors.WindowText,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            } else {
                var swatch = new Rectangle(e.Bounds.X+12,e.Bounds.Y+6,22,22);
                using (var brush = new SolidBrush(Color.FromArgb(220,239,231))) e.Graphics.FillEllipse(brush,swatch);
                var marker = site.Trim().Length == 0 ? "·" : site.Trim().Substring(0,1).ToUpperInvariant();
                TextRenderer.DrawText(e.Graphics,marker,e.Font,swatch,UI.Accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                var text = new Rectangle(e.Bounds.X+44,e.Bounds.Y,e.Bounds.Width-50,e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics,site,e.Font,text,selected ? SystemColors.HighlightText : UI.Ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (!selected) {
                    using (var pen = new Pen(Color.FromArgb(231,240,235)))
                        e.Graphics.DrawLine(pen,e.Bounds.X+10,e.Bounds.Bottom-1,e.Bounds.Right-10,e.Bounds.Bottom-1);
                }
            }
            e.DrawFocusRectangle();
        }

        void ReloadProfiles(Guid id) {
            var items = profiles.Load();
            loadingProfiles = true;
            profilePicker.Items.Clear(); profilePicker.Items.Add("Sessão avulsa");
            profilePicker.Items.AddRange(items.OrderBy(item => item.Name,StringComparer.CurrentCultureIgnoreCase).ToArray());
            var selected = items.FirstOrDefault(item => item.Id == id);
            profilePicker.SelectedItem = selected == null ? profilePicker.Items[0] : (object)selected;
            loadingProfiles = false;
            profilesReady = true;
            if (active == null) ApplyProfile();
        }
        string CurrentSoundPath() {
            if (!persistPreferences) return null;
            var selected = profilePicker.SelectedItem as FocusProfile;
            return Path.Combine(Path.GetDirectoryName(prefs),
                "som-" + (selected == null ? "avulsa" : selected.Id.ToString("N")) + ".txt");
        }
        void PersistCurrentMix() {
            if (pomodoro != null) {
                pomodoro.Sound.CopyFrom(audio.CurrentMix);
                pomodoro.Sound.Save(soundPath);
            } else {
                audio.CurrentMix.Save(CurrentSoundPath());
            }
        }
        void OpenMixer() {
            if (soundsWindow == null || soundsWindow.IsDisposed) {
                if (!audio.Active && !audio.HasSound && pomodoro == null) {
                    audio.ApplyMix(SoundSettings.Load(CurrentSoundPath()),false);
                }
                soundsWindow = new AmbientSounds(audio,PersistCurrentMix);
                soundsWindow.Show(this);
            } else {
                if (!soundsWindow.Visible) soundsWindow.Show();
                soundsWindow.Activate();
            }
        }
        internal void MinimizeToTray() {
            if (IsDisposed || Disposing) return;
            inTray = true;
            Hide();
            UpdateFloatingClock();
            UpdateTrayState();
        }
        internal void RestoreFromTray() {
            if (IsDisposed || Disposing || restoring) return;
            restoring = true;
            try {
                inTray = false;
                if (!Visible) Show();
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                BringToFront();
                Activate();
            } finally {
                restoring = false;
            }
            UpdateFloatingClock();
            UpdateTrayState();
        }
        void UpdateTrayState() {
            if (trayIcon == null || IsDisposed || Disposing) return;
            string summary;
            if (active != null) {
                summary = active.OpenEnded ? "Foco sem prazo"
                    : (pomodoro != null ? "Pomodoro · foco " : "Foco · ") + countdown.Text;
            } else if (pomodoro != null) {
                summary = pomodoro.Phase == PomodoroPhase.Break ? "Pomodoro · pausa " + countdown.Text : "Pomodoro · pausa concluída";
            } else {
                summary = "Ritmo Foco · Pronto";
            }
            trayStatus.Text = summary;
            trayIcon.Text = summary.Length <= 63 ? summary : summary.Substring(0,63);
            traySoundToggle.Visible = audio.Active && audio.HasSound;
            traySoundToggle.Text = audio.Playing ? "Pausar som" : "Retomar som";
            trayClockToggle.Visible = active != null || pomodoro != null || completedPomodoro > 0;
            trayClockToggle.Text = floatingHidden ? "Mostrar cronômetro" : "Ocultar cronômetro";
        }
        void PlayChimeIfEnabled() {
            if (persistPreferences && audio.CurrentMix.ChimeEnabled) FocusChime.Play();
        }
        void UpdateAudioControls() {
            if (IsDisposed || Disposing) return;
            bool showAmbient = audio.Active && audio.HasSound;
            ambientToggle.Text = showAmbient ? (audio.Playing ? "Pausar som" : "Retomar som") : "Ouvir sons…";
            ambientToggle.AccessibleDescription = showAmbient ? audio.CurrentMix.Summary() : null;
            syncingAudio = true;
            try {
                soundVolume.Value = audio.CurrentMix.MasterVolume;
            } finally {
                syncingAudio = false;
            }
            bool resting = active == null && pomodoro != null && pomodoro.Phase == PomodoroPhase.Break;
            soundLabel.Visible = soundVolume.Visible = showAmbient && (active != null || resting);
            UpdateTrayState();
        }
        void ApplyProfile() {
            var selected = profilePicker.SelectedItem as FocusProfile;
            sites.Text = selected == null ? manualSites : string.Join(Environment.NewLine,selected.Sites);
            minutes.Value = selected == null ? manualMinutes : selected.Minutes;
            if (!audio.Active && !audio.Playing && pomodoro == null && persistPreferences) {
                audio.ApplyMix(SoundSettings.Load(CurrentSoundPath()),false);
            }
        }
        bool RefreshClock() {
            bool rest = active == null && pomodoro != null && pomodoro.Phase == PomodoroPhase.Break;
            if (!rest && active != null && active.OpenEnded) { countdown.Text = "Sem prazo"; return true; }
            var end = rest ? pomodoro.BreakEnd : active == null ? DateTime.UtcNow : active.End;
            double seconds = (end - DateTime.UtcNow).TotalSeconds;
            if (seconds <= 0 && audio.Playing) audio.Pause();
            var remaining = TimeSpan.FromSeconds(Math.Max(0,Math.Ceiling(seconds)));
            string value = ((int)remaining.TotalHours).ToString("00") + remaining.ToString(@"\:mm\:ss");
            if (countdown.Text != value) {
                countdown.Text = value;
                UpdateTrayState();
            }
            if (floatingClock != null && floatingClock.Visible)
                floatingClock.UpdateDisplay(value,rest ? "Pausa · sites liberados" : seconds <= 0 ? "Aguardando liberação" :
                    pomodoro != null ? "Pomodoro · foco" : "Tempo de foco restante");
            return seconds > 0;
        }
        void UpdateFloatingClock() {
            bool showControl = active != null || pomodoro != null || completedPomodoro > 0;
            floatingToggle.Visible = showControl;
            floatingToggle.Text = floatingHidden ? "Mostrar cronômetro" : "Ocultar cronômetro";
            if (!showControl || floatingHidden || (!Visible && !inTray)) {
                if (floatingClock != null) floatingClock.Hide();
                return;
            }
            if (floatingClock == null || floatingClock.IsDisposed) {
                floatingClock = new FloatingClock();
                floatingClock.FormClosing += delegate(object sender, FormClosingEventArgs args) {
                    if (args.CloseReason != CloseReason.UserClosing) return;
                    args.Cancel = true;
                    floatingHidden = true;
                    UpdateFloatingClock();
                };
                floatingClock.PlaceOn(Screen.FromControl(this));
            }
            if (active != null) {
                floatingClock.UpdateDisplay(countdown.Text,active.OpenEnded ? "Foco sem limite de tempo" : active.End <= DateTime.UtcNow ? "Aguardando liberação" :
                    pomodoro != null ? "Pomodoro · foco" : "Tempo de foco restante");
            } else if (pomodoro != null) {
                if (pomodoro.Phase == PomodoroPhase.Break) floatingClock.UpdateDisplay(countdown.Text,"Pausa · sites liberados");
                else floatingClock.UpdateDisplay("Pausa concluída","Volte à janela para iniciar o foco");
            } else if (completedPomodoro > 0) {
                floatingClock.UpdateDisplay("Ciclo concluído","Sites liberados");
            }
            if (!floatingClock.Visible) floatingClock.Show();
        }
        void OfferBreak() {
            deciding = true;
            audio.Pause();
            try {
                if (floatingClock != null) floatingClock.Hide();
                RestoreFromTray();
                string message = "Você focou por " + PomodoroCycle.Duration(pomodoro.BlockMinutes) +
                    ". Você tem direito a " + PomodoroCycle.Duration(pomodoro.BreakMinutes) + " de descanso.\r\n\r\nDeseja descansar agora?";
                bool rest = MessageBox.Show(this,message,"Ritmo Foco · bloco concluído",MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information) == DialogResult.Yes;
                bool keep = rest && audio.Active && audio.HasSound && MessageBox.Show(this,"Deseja parar o som durante o descanso?",
                    "Ritmo Foco · som da pausa",MessageBoxButtons.YesNo,MessageBoxIcon.Question) == DialogResult.No;
                pomodoro.Decide(rest,DateTime.UtcNow);
                if (keep) audio.Play();
            } finally { deciding = false; }
        }
        void Sync() {
            if (deciding) return;
            timer.Stop();
            try {
                var previousActive = active;
                bool wasActive = previousActive != null;
                var session = readSession();
                retryRead = false;
                if (!initialSessionRead) {
                    initialSessionRead = true;
                    resumedSessionId = session == null ? null : session.Id;
                } else if (session == null || session.Id != resumedSessionId) resumedSessionId = null;
                if (!wasActive && session != null) {
                    if (pomodoro == null || pomodoro.Completed == 0) { sessionDraft = sites.Text; draftMinutes = minutes.Value; }
                    floatingHidden = false;
                }
                active = session; bool on = active != null;
                if (pomodoro != null) {
                    var phaseBefore = pomodoro.Phase;
                    pomodoro.Observe(session,DateTime.UtcNow);
                    if (pomodoro.Phase == PomodoroPhase.Decision) {
                        stats.Record(DateTime.UtcNow,pomodoro.BlockMinutes,true,trackedProfileName);
                        PlayChimeIfEnabled();
                        OfferBreak();
                    } else if (phaseBefore == PomodoroPhase.Break && (pomodoro.Phase == PomodoroPhase.Ready || pomodoro.Phase == PomodoroPhase.Complete)) {
                        PlayChimeIfEnabled();
                    }
                    if (pomodoro.Phase == PomodoroPhase.Ready) audio.Pause();
                    else if (pomodoro.Phase != PomodoroPhase.Focus && pomodoro.Phase != PomodoroPhase.Break) audio.Stop();
                    if (pomodoro.Phase == PomodoroPhase.Complete) { completedPomodoro = pomodoro.Completed; pomodoro = null; }
                    else if (pomodoro.Phase == PomodoroPhase.Interrupted) pomodoro = null;
                } else if (previousActive != null && session == null) {
                    if (!earlyStopped && !previousActive.OpenEnded && DateTime.UtcNow >= previousActive.End.AddSeconds(-5)) {
                        if (previousActive.Id == trackedSessionId && trackedPlannedMinutes > 0) {
                            stats.Record(DateTime.UtcNow,trackedPlannedMinutes,false,trackedProfileName);
                        }
                        PlayChimeIfEnabled();
                    }
                    earlyStopped = false;
                    trackedSessionId = null;
                }
                bool between = !on && pomodoro != null;
                bool resting = between && pomodoro.Phase == PomodoroPhase.Break;
                editSites.Enabled = !busy;
                UpdateAudioControls();
                if (!on && wasActive) { sites.Text = sessionDraft; minutes.Value = draftMinutes; }
                sites.ReadOnly = on || between; minutes.Enabled = !on && !busy && mode == FocusMode.Single; action.Enabled = !busy && !resting;
                trialButton.Visible = !on;
                trialButton.Enabled = !busy;
                trialButton.Text = between ? "Encerrar ciclo" : "Testar bloqueio…";
                siteList.AccessibleName = on ? "Sites bloqueados" : "Sites a bloquear";
                editSites.Visible = !on && !between;
                editSites.Enabled = !busy;
                add.Visible = on; add.Enabled = on && !busy && active.End > DateTime.UtcNow;
                SetHeroState(on || between);
                modeRow.Enabled = !busy;
                extensions.Enabled = add.Enabled && !active.OpenEnded;
                UI.SetActionRowVisible(extensions,on && !active.OpenEnded);
                profileRow.Visible = !on && !between;
                profileRow.Enabled = !busy;
                UpdateDraftMode();
                heading.Text = pomodoro != null ? (on ? "Pomodoro · foco" : resting ? "Pomodoro · pausa" : "Próximo bloco") :
                    on ? (active.Id == resumedSessionId ? "Sessão retomada" : "Sessão em andamento") : completedPomodoro > 0 ? "Ciclo concluído" : "Nova sessão";
                UpdateSiteCaption();
                startSingle.Visible = !on && !between;
                startSingle.Enabled = !busy;
                action.Visible = on || between;
                action.Text = on ? "Encerrar foco antes do fim…" : "Iniciar próximo bloco";
                UI.StyleAction(action,!on);
                if (on) {
                    if (!sites.Lines.SequenceEqual(active.Sites)) sites.Lines = active.Sites;
                    if (!wasActive) {
                        sites.Select(0,0);
                        if (siteList.Focused && add.Enabled) add.Focus();
                    }
                    double remaining = (active.End - DateTime.UtcNow).TotalMilliseconds;
                    RefreshClock();
                    clockDetail.Text = active.OpenEnded ? "Sem prazo · encerre com a frase." : remaining > 0 ? (pomodoro != null ? "Bloco " + (pomodoro.Completed+1) + " de " + pomodoro.Total + " · " : "") +
                        "Liberação às " + active.End.ToLocalTime().ToString(active.End.ToLocalTime().Date == DateTime.Today ? "HH:mm" : "dd/MM HH:mm") : "Tempo concluído";
                    status.Text = active.OpenEnded ? "Os sites continuam bloqueados mesmo se você fechar a janela." : remaining > 0 ? (pomodoro != null ? "Minimize o Ritmo Foco para manter o ciclo. O bloqueio atual continua mesmo se fechar o app." :
                        "Os sites são liberados automaticamente no horário indicado. Você pode minimizar ou fechar a janela.") : "Aguardando a liberação agendada pelo Windows.";
                    if (remaining <= 0) action.Text = "Concluir liberação";
                    timer.Interval = remaining > 0 ? 250 : 5000; timer.Start();
                } else if (between) {
                    sites.Lines = pomodoro.Sites;
                    clockDetail.Text = "Blocos concluídos: " + pomodoro.Completed + " de " + pomodoro.Total;
                    status.Text = resting ? "Os sites estão liberados durante a pausa." : "Quando estiver pronto, inicie o próximo bloco.";
                    if (resting) { RefreshClock(); timer.Interval = 250; timer.Start(); }
                    else countdown.Text = "Pronto";
                } else {
                    status.Text = completedPomodoro > 0 ? "Sites liberados. " + completedPomodoro + " blocos concluídos." : "O bloqueio afeta todas as contas do computador.";
                    if (!profilesReady) {
                        try { ReloadProfiles(Guid.Empty); }
                        catch (Exception) { status.Text = "Não foi possível carregar os perfis salvos. Você ainda pode iniciar uma sessão avulsa."; }
                    }
                }
                UpdateFloatingClock();
            } catch (Exception e) {
                add.Enabled = editSites.Enabled = startSingle.Enabled = action.Enabled = false;
                status.Text = "Falha ao ler a sessão: " + e.Message;
                retryRead = true;
                timer.Interval = 3000;
                timer.Start();
            }
        }
        async void Execute(SiteAction operation, int extra = 0, PomodoroCycle plan = null, string testDomain = null) {
            if (busy || deciding) return;
            busy = true; modeRow.Enabled = editSites.Enabled = false; profileRow.Enabled = extensions.Enabled = add.Enabled = action.Enabled = startSingle.Enabled = false;
            try {
                Session current = readSession();
                if (operation == SiteAction.TestBlock) {
                    if (current != null) return;
                    current = new Session { Id = Guid.NewGuid().ToString("N"), Sites = new[] {testDomain} };
                } else if (operation == SiteAction.Start) {
                    if (current != null) return;
                    string[] domains = plan == null ? Session.DomainLines(sites.Text) : plan.Sites;
                    int? duration = plan == null && mode == FocusMode.Unlimited ? (int?)null :
                        (plan == null ? (int)minutes.Value : plan.FocusMinutes);
                    using (var confirm = new StartConfirmation(duration,plan != null)) {
                        if (confirm.ShowDialog(this) != DialogResult.OK) return;
                    }
                    current = new Session {
                        Id = Guid.NewGuid().ToString("N"), Sites = domains,
                        End = duration.HasValue ? DateTime.UtcNow.AddMinutes(duration.Value) : DateTime.MaxValue
                    };
                } else if (current == null || active == null || current.Id != active.Id) return;
                else if (operation == SiteAction.Extend) current.ExtensionMinutes = extra;
                else if (operation == SiteAction.Add) {
                    using (var editor = new AddSites(current.Sites)) {
                        if (editor.ShowDialog(this) != DialogResult.OK) return;
                        current.Sites = editor.Domains;
                    }
                }
                if (operation == SiteAction.TestBlock) status.Text = "Verificando o bloqueio e a liberação no Windows…";
                int result = await System.Threading.Tasks.Task.Run(() => apply(current,operation));
                if (result == 15) return;
                if (result == 18) throw new InvalidOperationException("Não foi possível confirmar a remoção das regras do teste. O Windows vai tentar removê-las automaticamente.");
                if (result == 19) throw new InvalidOperationException("O teste terminou e as regras foram removidas, mas o Windows não confirmou todas as entradas de bloqueio.");
                if (operation == SiteAction.TestBlock && result == 0) {
                    MessageBox.Show(this,"O Windows registrou e removeu as regras de bloqueio de " + testDomain + ".", "Teste concluído",
                        MessageBoxButtons.OK,MessageBoxIcon.Information);
                    return;
                }
                if (result != 0) throw new InvalidOperationException(result == 13 ? "Já existe uma entrada no arquivo hosts para um desses domínios. Escolha outro domínio ou revise a entrada existente." :
                    result == 12 ? "Outra sessão já está ativa." : result == 14 ? "A sessão já terminou. Confira a lista antes de iniciar outra." :
                    result == 16 ? "A lista completa pode ter até 50 domínios e 2.000 caracteres." :
                    result == 17 ? "O tempo restante pode chegar a 24 horas." : "O Windows não concluiu a alteração. Confira a permissão de administrador, o Agendador de Tarefas e o acesso ao arquivo hosts.");
                if (operation == SiteAction.Start) {
                    completedPomodoro = 0;
                    var selected = profilePicker.SelectedItem as FocusProfile;
                    trackedSessionId = current.Id;
                    trackedStartUtc = DateTime.UtcNow;
                    trackedPlannedMinutes = plan != null ? plan.FocusMinutes : (current.OpenEnded ? 0 : (int)minutes.Value);
                    trackedProfileName = selected == null ? "Sessão avulsa" : selected.Name;
                    earlyStopped = false;
                    if (plan == null && !audio.Active) {
                        var saved = SoundSettings.Load(CurrentSoundPath());
                        if (saved.HasSound) audio.ApplyMix(saved,true);
                    }
                }
                if (operation == SiteAction.Start && plan != null) {
                    plan.Started(current); pomodoro = plan;
                    plan.Sound.Save(soundPath);
                    audio.ApplyMix(plan.Sound,plan.Sound.HasSound);
                }
                if (operation == SiteAction.Extend && trackedSessionId == current.Id) trackedPlannedMinutes += extra;
                if (operation == SiteAction.Stop) {
                    if (current.OpenEnded && trackedSessionId == current.Id) {
                        int elapsed = (int)Math.Floor((DateTime.UtcNow - trackedStartUtc).TotalMinutes);
                        if (elapsed >= 1) stats.Record(DateTime.UtcNow,elapsed,false,trackedProfileName);
                    }
                    if (current.End > DateTime.UtcNow) {
                        earlyStopped = true;
                        trackedSessionId = null;
                    }
                    if (pomodoro != null && current.End > DateTime.UtcNow) { audio.Stop(); pomodoro = null; }
                }
                if (persistPreferences && (operation == SiteAction.Start || operation == SiteAction.Add)) {
                    var updated = readSession();
                    if (updated != null && updated.Id == current.Id)
                        try { Directory.CreateDirectory(Path.GetDirectoryName(prefs)); File.WriteAllLines(prefs,updated.Sites); } catch (Exception) { /* Preferences are optional. */ }
                }
            } catch (Win32Exception e) { MessageBox.Show(this,e.NativeErrorCode == 1223 ? "Permissão cancelada." : e.Message, Text); }
            catch (Exception e) { MessageBox.Show(this,e.Message,Text); }
            finally { busy = false; if (!IsDisposed) Sync(); }
        }
    }
    internal static class Program {
        internal static bool InstalledPath(string executable) {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Ritmo Foco");
            string expected = Path.Combine(folder,"RitmoFoco.exe");
            if (!string.Equals(Path.GetFullPath(executable),expected,StringComparison.OrdinalIgnoreCase)) return false;
            const FileSystemRights writes = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes |
                FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
                FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            foreach (string path in new[] {folder,expected}) {
                bool directory = path == folder;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
                FileSystemSecurity security = directory ? (FileSystemSecurity)Directory.GetAccessControl(path) : File.GetAccessControl(path);
                var owner = (SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier));
                if (!TrustedInstallerWriter(owner)) return false;
                foreach (FileSystemAccessRule ace in security.GetAccessRules(true,true,typeof(SecurityIdentifier))) {
                    if ((ace.PropagationFlags & PropagationFlags.InheritOnly) != 0 || ace.AccessControlType != AccessControlType.Allow) continue;
                    if ((ace.FileSystemRights & writes) != 0 && !TrustedInstallerWriter((SecurityIdentifier)ace.IdentityReference)) return false;
                }
            }
            return true;
        }
        static bool TrustedInstallerWriter(SecurityIdentifier sid) {
            return sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);
        }
        [STAThread] static int Main(string[] args) {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try {
                if (!InstalledPath(Application.ExecutablePath)) {
                    if (args.Length == 0) MessageBox.Show("Instale o Ritmo Foco antes de abrir. Use o atalho criado no menu Iniciar.", "Ritmo Foco");
                    return 10;
                }
                if (args.Length == 1 && args[0] == "--recuperar") {
                    using (var identity = WindowsIdentity.GetCurrent())
                        return identity.IsSystem ? Session.RecoverExpired() : 10;
                }
                if (args.Length != 0) return Autorizacao.Run(args);
                Autorizacao permission = null;
                try {
                    IntPtr owner = IntPtr.Zero;
                    using (var form = new Dashboard((session,operation) => {
                        if (permission == null) {
                            var before = DateTime.UtcNow;
                            permission = Autorizacao.Open(owner);
                            if (operation == SiteAction.Start && !session.OpenEnded) session.End += DateTime.UtcNow - before;
                        }
                        try { return permission.Apply(session,operation); }
                        catch (IOException) {
                            permission.Dispose();
                            permission = null;
                            throw new IOException("O auxiliar do Windows foi desconectado. Confira a sessão e tente novamente.");
                        }
                    })) {
                        form.HandleCreated += delegate { owner = form.Handle; };
                        owner = form.Handle;
                        Application.Run(form);
                    }
                } finally { if (permission != null) permission.Dispose(); }
                return 0;
            } catch (Win32Exception e) {
                if (e.NativeErrorCode != 1223) MessageBox.Show(e.Message, "Ritmo Foco");
            } catch (Exception e) { if (args.Length == 0) MessageBox.Show(e.Message, "Ritmo Foco"); }
            return 1;
        }
    }
}
