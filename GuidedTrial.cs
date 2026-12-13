using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RitmoFoco {
    internal enum ReleaseCheck { Confirmed, AccessUnconfirmed, BlockRemaining, VerificationUnavailable }

    internal static class GuidedTrial {
        public const string Site = "example.org";
        public static string[] Domains { get { return Session.Expand(new[] {Site}); } }

        public static string ReadReceipt(string path) {
            if (path == null || !File.Exists(path)) return null;
            try {
                string value = File.ReadAllText(path).Trim();
                Guid id;
                return Guid.TryParseExact(value,"N",out id) ? id.ToString("N") : null;
            } catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static void SaveReceipt(string path, string id) {
            if (path == null) return;
            string folder = Path.GetDirectoryName(path);
            string staged = Path.Combine(folder,Guid.NewGuid().ToString("N") + ".tmp");
            try {
                Directory.CreateDirectory(folder);
                File.WriteAllText(staged,id);
                if (File.Exists(path)) File.Replace(staged,path,null);
                else File.Move(staged,path);
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { TryDelete(staged); }
        }

        public static void ClearReceipt(string path, string id) {
            if (ReadReceipt(path) == id) TryDelete(path);
        }

        static void TryDelete(string path) {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static ReleaseCheck VerifyRelease(string hostsPath, string sessionId, Func<string,bool> canReach) {
            var names = Domains;
            if (HasBlock(hostsPath,sessionId,names)) return ReleaseCheck.BlockRemaining;
            bool reachable = names.All(canReach);
            // Another session may have started while HTTPS was being checked.
            if (HasBlock(hostsPath,sessionId,names)) return ReleaseCheck.BlockRemaining;
            return reachable ? ReleaseCheck.Confirmed : ReleaseCheck.AccessUnconfirmed;
        }

        static bool HasBlock(string path, string id, string[] names) {
            using (var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream,Encoding.UTF8,true)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    if (id != null && line.StartsWith("# RitmoFoco-v1 " + id + " ",StringComparison.Ordinal)) return true;
                    var match = Regex.Match(line,@"^(?:0\.0\.0\.0|::)\s+([^\s#]+)\s+# RitmoFoco-v1 [a-f0-9]{32}\s*$");
                    if (match.Success && names.Contains(match.Groups[1].Value,StringComparer.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        public static bool CheckHttps(string domain) {
            if (!Domains.Contains(domain,StringComparer.Ordinal)) throw new ArgumentException("Domínio fora do teste.");
            string curl = Path.Combine(Environment.SystemDirectory,"curl.exe");
            if (!File.Exists(curl)) return false;
            var command = new ProcessStartInfo(curl,
                "--disable --head --fail --silent --noproxy \"*\" --max-time 5 --output NUL https://" + domain + "/") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
            };
            using (var process = Process.Start(command)) {
                if (process.WaitForExit(7000)) return process.ExitCode == 0;
                try { process.Kill(); } catch (InvalidOperationException) { }
                return false;
            }
        }
    }

    internal sealed class TrialPreview : Form {
        public TrialPreview() {
            UI.Window(this,"Teste guiado",new Size(500,355),new Size(490,370));
            var grid = UI.Grid(); Controls.Add(grid);
            UI.Add(grid,UI.Title("Experimente por 1 minuto"),48);
            UI.Add(grid,UI.Label("O Ritmo Foco vai bloquear estes endereços:",10),36);
            var domains = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, BackColor = UI.Surface, ForeColor = UI.Ink,
                AccessibleName = "Endereços que serão bloqueados" };
            domains.Items.AddRange(GuidedTrial.Domains);
            UI.Add(grid,domains,0);
            var detail = UI.Label("São endereços de demonstração. Ao final, o Ritmo Foco verifica se ambos voltaram a responder por HTTPS.",10);
            detail.ForeColor = UI.Muted;
            UI.Add(grid,detail,64);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var start = UI.Button("Iniciar teste",true); start.DialogResult = DialogResult.OK;
            var cancel = UI.Button("Cancelar"); cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(start); actions.Controls.Add(cancel); UI.AddActionRow(grid,actions);
            CancelButton = cancel; AcceptButton = start;
        }
    }

    internal sealed class FloatingClock : Form {
        readonly Label value = UI.Label("",23);
        readonly Label caption = UI.Label("",10);

        public FloatingClock() {
            UI.Window(this,"Ritmo Foco",new Size(274,95),Size.Empty);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; MaximizeBox = false; MinimizeBox = false;
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12,3,12,4), BackColor = UI.Hero };
            Controls.Add(table);
            value.Font = new Font("Segoe UI Semibold",23); value.ForeColor = caption.ForeColor = UI.HeroText;
            value.AccessibleName = "Tempo ou estado da sessão";
            caption.AccessibleName = "Detalhes da sessão";
            UI.Add(table,value,0); UI.Add(table,caption,26);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public void PlaceOn(Screen screen) {
            var area = screen.WorkingArea;
            Location = new Point(Math.Max(area.Left,area.Right-Width-16),Math.Max(area.Top,area.Bottom-Height-16));
        }

        public void UpdateDisplay(string time, string detail) {
            if (value.Text != time) value.Text = time;
            if (caption.Text != detail) caption.Text = detail;
        }
    }
}
