using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RitmoFoco {
    internal sealed class Privacidade : Form {
        internal static void ClearPreferences(string folder) {
            if (!Directory.Exists(folder)) return;
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Pasta redirecionada. Confira seus dados no Explorador.");
            foreach (string file in Directory.GetFiles(folder)) {
                if (Regex.IsMatch(Path.GetFileName(file), @"\A(?:profiles\.xml(?:\.lock)?|stats\.xml(?:\.lock)?|sites\.txt|teste-guiado\.txt|som-(?:avulsa|[0-9a-f]{32})\.txt)\z"))
                    File.Delete(file);
            }
        }
        public Privacidade(string folder, bool canClear) {
            UI.Window(this,"Privacidade e sons",new Size(620,500),new Size(420,340));
            var grid = UI.Grid(); Controls.Add(grid);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            foreach (string resource in new[] { "Privacidade.txt", "LICENCAS.txt" }) {
                var page = new TabPage(resource == "Privacidade.txt" ? "Privacidade e permissões" : "Sons e créditos");
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))) {
                    page.Controls.Add(new RichTextBox { ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                        BackColor = UI.Surface, ForeColor = UI.Ink, Text = reader.ReadToEnd(), DetectUrls = false });
                }
                page.Padding = new Padding(14);
                tabs.TabPages.Add(page);
            }
            UI.Add(grid,tabs,0);
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var close = UI.Button("Fechar"); close.DialogResult = DialogResult.Cancel; CancelButton = close;
            var clear = UI.Button("Apagar meus dados"); clear.Enabled = canClear;
            clear.Click += delegate {
                if (MessageBox.Show(this,"Apagar os perfis, sites salvos e preferências desta conta e fechar o aplicativo? Essa ação é permanente.",
                    Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try { ClearPreferences(folder); DialogResult = DialogResult.OK; }
                catch (Exception e) { MessageBox.Show(this,"Não foi possível concluir a exclusão. " + e.Message,Text); }
            };
            row.Controls.Add(close); row.Controls.Add(clear); UI.AddActionRow(grid,row);
        }
    }
}
