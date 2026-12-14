using System;
using System.Drawing;
using System.Windows.Forms;

namespace RitmoFoco {
    internal enum PomodoroPhase { Ready, Focus, Decision, Break, Complete, Interrupted }

    internal sealed class PomodoroCycle {
        public readonly int FocusMinutes;
        public readonly int BreakMinutes;
        public readonly int Total;
        public int Completed { get; private set; }
        public string[] Sites { get; private set; }
        public PomodoroPhase Phase { get; private set; }
        public DateTime BreakEnd { get; private set; }
        public SoundSettings Sound = new SoundSettings();
        public int BlockMinutes { get; private set; }
        DateTime originalEnd;
        string focusId;
        DateTime focusEnd;

        public PomodoroCycle(int focusMinutes,int breakMinutes,int total,string[] sites) {
            FocusMinutes = focusMinutes; BreakMinutes = breakMinutes; Total = total; Sites = sites;
            Phase = PomodoroPhase.Ready;
        }

        public void Started(Session session) {
            focusId = session.Id;
            focusEnd = session.End;
            originalEnd = focusEnd;
            BlockMinutes = FocusMinutes;
            Phase = PomodoroPhase.Focus;
        }

        public void Observe(Session session,DateTime now) {
            if (session != null) {
                if (Phase != PomodoroPhase.Focus || session.Id != focusId) { Phase = PomodoroPhase.Interrupted; return; }
                focusEnd = session.End;
                BlockMinutes = FocusMinutes + (int)Math.Round((focusEnd-originalEnd).TotalMinutes);
                Sites = session.Sites;
                return;
            }
            // A pause begins only after the system reports that the focus session was removed.
            if (Phase == PomodoroPhase.Focus) {
                if (now < focusEnd) { Phase = PomodoroPhase.Interrupted; return; }
                Completed++;
                Phase = PomodoroPhase.Decision;
            } else if (Phase == PomodoroPhase.Break && now >= BreakEnd) {
                Phase = Completed == Total ? PomodoroPhase.Complete : PomodoroPhase.Ready;
            }
        }

        public void Decide(bool rest,DateTime now) {
            if (Phase != PomodoroPhase.Decision) return;
            if (rest) {
                BreakEnd = now.AddMinutes(BreakMinutes);
                Phase = PomodoroPhase.Break;
            } else Phase = Completed == Total ? PomodoroPhase.Complete : PomodoroPhase.Ready;
        }

        public static string Duration(int value) { return value + (value == 1 ? " minuto" : " minutos"); }
    }

    internal sealed class PomodoroDialog : Form {
        readonly NumericUpDown focus = new NumericUpDown { Minimum = 1, Maximum = 120, Value = 25, AccessibleName = "Duração do foco em minutos" };
        readonly NumericUpDown pause = new NumericUpDown { Minimum = 1, Maximum = 60, Value = 5, AccessibleName = "Duração da pausa em minutos" };
        readonly NumericUpDown blocks = new NumericUpDown { Minimum = 1, Maximum = 12, Value = 4, AccessibleName = "Quantidade de blocos de foco" };
        readonly string[] sites;
        readonly ComboBox track = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, AccessibleName = "Som de foco" };
        readonly TrackBar volume = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Width = 220, Height = 30, AutoSize = false, AccessibleName = "Volume" };
        public PomodoroCycle Plan { get { return new PomodoroCycle((int)focus.Value,(int)pause.Value,(int)blocks.Value,sites) {
            Sound = new SoundSettings { Track = track.SelectedIndex, Volume = volume.Value }
        }; } }

        public PomodoroDialog(string[] domains,string preferences = null) {
            sites = domains;
            UI.Window(this,"Configurar Pomodoro",new Size(525,445),new Size(510,460));
            var grid = UI.Grid(); Controls.Add(grid);
            UI.Add(grid,UI.Title("Configurar Pomodoro"),48);
            AddSetting(grid,"Minutos de foco",focus);
            AddSetting(grid,"Minutos de pausa",pause);
            AddSetting(grid,"Blocos de foco",blocks);
            var sound = SoundSettings.Load(preferences);
            track.Items.AddRange(FocusAudio.Labels);
            track.SelectedIndex = sound.Track; volume.Value = sound.Volume;
            AddSetting(grid,"Som de foco",track); AddSetting(grid,"Volume",volume);
            UI.Add(grid,UI.Label("Os sites ficam bloqueados durante o foco. Ao fim de cada bloco, você decide se quer descansar e continuar ouvindo.",10),0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var start = UI.Button("Iniciar Pomodoro",true); start.DialogResult = DialogResult.OK;
            var cancel = UI.Button("Cancelar"); cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(start); actions.Controls.Add(cancel); UI.AddActionRow(grid,actions);
            AcceptButton = start; CancelButton = cancel;
        }

        static void AddSetting(TableLayoutPanel grid,string name,Control input) {
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill };
            row.Controls.Add(new Label { Text = name, Width = 145, Height = 26, TextAlign = ContentAlignment.MiddleLeft });
            row.Controls.Add(input);
            UI.AddActionRow(grid,row);
        }
    }
}
