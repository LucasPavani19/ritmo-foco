using System;
using System.Drawing;
using System.Windows.Forms;

namespace RitmoFoco {
    internal sealed class TrialPreview : Form {
        public string SelectedDomain { get { return (string)domains.SelectedItem; } }
        readonly ComboBox domains = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Domínio para testar" };

        public TrialPreview(string[] sites) {
            UI.Window(this,"Testar bloqueio",new Size(500,300),new Size(435,305));
            var grid = UI.Grid();
            Controls.Add(grid);
            UI.Add(grid,UI.Title("Qual site quer testar?"),48);
            domains.Items.AddRange(sites);
            domains.SelectedIndex = 0;
            UI.Add(grid,domains,44);
            var detail = UI.Label("O Ritmo Foco aplica e remove o bloqueio deste domínio e dos endereços associados no Windows. O resultado aparece aqui em alguns segundos.",10);
            detail.ForeColor = UI.Muted;
            UI.Add(grid,detail,0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var start = UI.Button("Testar agora",true); start.DialogResult = DialogResult.OK;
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
