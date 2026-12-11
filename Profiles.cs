using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RitmoFoco {
    internal sealed class FocusProfile {
        public Guid Id;
        public string Name;
        public int Minutes;
        public string[] Sites;
        public override string ToString() { return Name; }
    }

    internal sealed class ProfileStore {
        readonly string path;
        public ProfileStore(string path) { this.path = path; }

        public FocusProfile[] Load() {
            if (!File.Exists(path)) return new[] {
                new FocusProfile { Id = new Guid("4a751260-1b11-461f-ad60-9014b5e6ac01"), Name = "Trabalho", Minutes = 45,
                    Sites = new[] {"youtube.com","instagram.com","facebook.com","tiktok.com"} },
                new FocusProfile { Id = new Guid("4a751260-1b11-461f-ad60-9014b5e6ac02"), Name = "Estudo", Minutes = 25,
                    Sites = new[] {"instagram.com","facebook.com","tiktok.com"} }
            };
            var root = XDocument.Load(path).Root;
            if (root == null || root.Name != "profiles") throw new FormatException("Arquivo de perfis inválido.");
            return root.Elements("profile").Select(node => {
                int duration = (int)node.Attribute("minutes");
                if (duration < 1 || duration > 1440) throw new FormatException("Duração de perfil inválida.");
                return new FocusProfile { Id = Guid.Parse((string)node.Attribute("id")), Name = ValidateName((string)node.Attribute("name")),
                    Minutes = duration, Sites = Session.DomainLines(string.Join("\n",node.Elements("site").Select(site => site.Value))) };
            }).ToArray();
        }

        public static string ValidateName(string name) {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 45) throw new FormatException("Escolha um nome com 1 a 45 caracteres.");
            if (string.Equals(name,"Sessão avulsa",StringComparison.OrdinalIgnoreCase)) throw new FormatException("Escolha outro nome para o perfil.");
            return name;
        }

        public void Save(FocusProfile profile) { Update(profile.Id, profile); }
        public void Remove(Guid id) { Update(id, null); }

        void Update(Guid id, FocusProfile replacement) {
            var folder = Path.GetDirectoryName(path);
            Directory.CreateDirectory(folder);
            using (var guard = new FileStream(path + ".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
                var profiles = Load().ToList();
                var index = profiles.FindIndex(item => item.Id == id);
                if (replacement == null) {
                    if (index < 0) return;
                    profiles.RemoveAt(index);
                } else {
                    if (profiles.Any(item => item.Id != id && string.Equals(item.Name,replacement.Name,StringComparison.OrdinalIgnoreCase)))
                        throw new FormatException("Já existe um perfil com esse nome.");
                    if (index < 0) profiles.Add(replacement); else profiles[index] = replacement;
                }
                var document = new XDocument(new XElement("profiles",profiles.Select(item => new XElement("profile",
                    new XAttribute("id",item.Id),new XAttribute("name",item.Name),new XAttribute("minutes",item.Minutes),
                    item.Sites.Select(site => new XElement("site",site))))));
                string temp = Path.Combine(folder,Guid.NewGuid().ToString("N") + ".tmp");
                try {
                    document.Save(temp);
                    if (File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
                } finally { File.Delete(temp); }
            }
        }
    }

    internal sealed class ProfilesDialog : Form {
        readonly ProfileStore store;
        readonly ComboBox profiles = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = "Perfil para editar" };
        readonly TextBox name = new TextBox { Dock = DockStyle.Fill, MaxLength = 45, AccessibleName = "Nome do perfil" };
        readonly NumericUpDown minutes = new NumericUpDown { Minimum = 1, Maximum = 1440, AccessibleName = "Duração em minutos" };
        readonly TextBox sites = new TextBox { Multiline = true, AcceptsReturn = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AccessibleName = "Sites do perfil, um por linha" };
        readonly Button remove = UI.Button("Excluir perfil");
        readonly Label feedback = UI.Label("",10);
        readonly string draftSites;
        readonly int draftMinutes;
        bool loading;
        public Guid SelectedId { get; private set; }
        public bool ProfilesChanged { get; private set; }

        public ProfilesDialog(ProfileStore store, Guid selected, string draftSites, int draftMinutes) {
            this.store = store; this.draftSites = draftSites; this.draftMinutes = draftMinutes; SelectedId = selected;
            UI.Window(this,"Perfis de foco",new Size(610,545),new Size(550,520));
            UI.Input(name); UI.Input(sites);
            var grid = UI.Grid(); Controls.Add(grid);
            UI.Add(grid,UI.Title("Perfis de foco"),48);
            UI.Add(grid,UI.Label("Salve uma lista de sites e uma duração para cada rotina.",10),34);
            var picker = new FlowLayoutPanel { Dock = DockStyle.Fill };
            var create = UI.Button("Novo perfil");
            picker.Controls.Add(profiles); picker.Controls.Add(create); UI.AddActionRow(grid,picker);
            UI.Add(grid,UI.Label("Nome do perfil",10),28); UI.Add(grid,name,33);
            var duration = new FlowLayoutPanel { Dock = DockStyle.Fill };
            duration.Controls.Add(new Label { Text = "Duração em minutos", AutoSize = true, Margin = new Padding(0,7,8,0) });
            duration.Controls.Add(minutes); UI.AddActionRow(grid,duration);
            UI.Add(grid,UI.Label("Sites a bloquear · um domínio por linha",10),29);
            UI.Add(grid,sites,0); UI.AddActionRow(grid,UI.Suggestions(sites)); UI.Add(grid,feedback,40);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var close = UI.Button("Fechar"); var save = UI.Button("Salvar perfil",true);
            close.DialogResult = DialogResult.Cancel; CancelButton = close;
            actions.Controls.Add(save); actions.Controls.Add(close); actions.Controls.Add(remove); UI.AddActionRow(grid,actions);
            profiles.SelectedIndexChanged += delegate { if (!loading) ShowEditor(profiles.SelectedItem as FocusProfile); };
            create.Click += delegate { profiles.SelectedIndex = 0; ShowEditor(null); name.Focus(); };
            save.Click += delegate {
                try {
                    var previous = profiles.SelectedItem as FocusProfile;
                    var profile = new FocusProfile { Id = previous == null ? Guid.NewGuid() : previous.Id, Name = ProfileStore.ValidateName(name.Text),
                        Minutes = (int)minutes.Value, Sites = Session.DomainLines(sites.Text) };
                    store.Save(profile); ProfilesChanged = true; SelectedId = profile.Id; Reload(profile.Id); ShowFeedback("Perfil salvo.",false);
                } catch (Exception ex) { ShowFeedback(ex.Message,true); }
            };
            remove.Click += delegate {
                var profile = profiles.SelectedItem as FocusProfile;
                if (profile == null || MessageBox.Show(this,"Excluir o perfil “" + profile.Name + "”?",Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try {
                    store.Remove(profile.Id);
                    ProfilesChanged = true;
                    if (SelectedId == profile.Id) SelectedId = Guid.Empty;
                    Reload(Guid.Empty); ShowFeedback("Perfil excluído.",false);
                } catch (Exception ex) { ShowFeedback(ex.Message,true); }
            };
            Reload(selected);
        }

        void Reload(Guid selected) {
            var items = store.Load();
            loading = true;
            profiles.Items.Clear(); profiles.Items.Add("Novo perfil");
            profiles.Items.AddRange(items.OrderBy(item => item.Name,StringComparer.CurrentCultureIgnoreCase).ToArray());
            var choice = items.FirstOrDefault(item => item.Id == selected);
            profiles.SelectedItem = choice == null ? profiles.Items[0] : (object)choice;
            loading = false;
            ShowEditor(choice);
        }

        void ShowEditor(FocusProfile profile) {
            name.Text = profile == null ? "" : profile.Name;
            sites.Text = profile == null ? draftSites : string.Join(Environment.NewLine,profile.Sites);
            minutes.Value = profile == null ? draftMinutes : profile.Minutes;
            remove.Enabled = profile != null;
            ShowFeedback("",false);
        }

        void ShowFeedback(string message, bool error) {
            feedback.Text = message; feedback.ForeColor = error ? Color.Maroon : Color.Teal;
        }
    }
}
