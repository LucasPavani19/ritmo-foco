using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Media;

namespace RitmoFoco {
    internal sealed class FocusAudio : IDisposable {
        internal static readonly string[] Labels = { "Silêncio", "Chuva leve", "Ondas do mar", "Pássaros", "Lareira", "Piano · Gymnopédie nº 1" };
        internal static readonly string[] Assets = { "", "rain", "ocean", "birds", "fire", "piano" };
        MediaPlayer player;
        string file;
        int current;
        public bool Playing { get; private set; }
        public event Action Failed;

        public void SetVolume(int volume) {
            if (player != null) player.Volume = volume / 100.0;
        }

        public void Play(int track,int volume) {
            if (track == 0) { Dispose(); return; }
            try {
                if (player == null || current != track) {
                    Dispose();
                    file = Path.Combine(Path.GetTempPath(),"RitmoFoco-" + Guid.NewGuid().ToString("N") + ".mp3");
                    using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(Assets[track] + ".mp3"))
                    using (var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        resource.CopyTo(output);
                    player = new MediaPlayer();
                    current = track;
                    player.MediaEnded += delegate(object sender,EventArgs e) {
                        if (sender != player || !Playing) return;
                        player.Position = TimeSpan.Zero;
                        player.Play();
                    };
                    var openedPlayer = player;
                    player.MediaFailed += delegate {
                        if (openedPlayer == player) ReportFailure();
                    };
                    player.Open(new Uri(file));
                }
                SetVolume(volume);
                Playing = true;
                player.Play();
            } catch (Exception) { ReportFailure(); }
        }

        void ReportFailure() {
            Dispose();
            if (Failed != null) Failed();
        }

        public void Pause() {
            Playing = false;
            if (player != null) player.Pause();
        }

        public void Dispose() {
            Playing = false;
            var previous = player;
            player = null;
            if (previous != null) previous.Close();
            if (file != null) {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                file = null;
            }
        }
    }

    internal sealed class SoundSettings {
        public int Track;
        public int Volume = 30;

        public static SoundSettings Load(string path) {
            var settings = new SoundSettings();
            try {
                if (File.Exists(path)) {
                    var fields = File.ReadAllLines(path);
                    int index,level;
                    if (fields.Length == 2 && int.TryParse(fields[0],out index) && index >= 0 && index < FocusAudio.Labels.Length &&
                        int.TryParse(fields[1],out level) && level >= 0 && level <= 100) {
                        settings.Track = index; settings.Volume = level;
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return settings;
        }
        public void Save(string path) {
            if (path == null) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path,new[] { Track.ToString(),Volume.ToString() });
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
    internal sealed class AmbientSounds : Form {
        readonly FocusAudio audio = new FocusAudio();

        readonly ComboBox track = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Som ambiente" };
        readonly TrackBar volume = new TrackBar { Dock = DockStyle.Top, Minimum = 0, Maximum = 100, Value = 30, TickStyle = TickStyle.None, AccessibleName = "Volume" };
        readonly Button stop = UI.Button("Parar");
        bool hasTrack;
        internal bool Playing { get { return audio.Playing; } }
        internal string CurrentSound { get { return hasTrack ? FocusAudio.Labels[track.SelectedIndex + 1] : null; } }
        internal event Action PlaybackChanged;

        void NotifyPlayback() {
            stop.Enabled = hasTrack;
            if (PlaybackChanged != null) PlaybackChanged();
        }

        void PlaySelected() {
            hasTrack = true;
            audio.Play(track.SelectedIndex + 1,volume.Value);
            hasTrack = audio.Playing;
            NotifyPlayback();
        }

        internal void TogglePlayback() {
            if (!hasTrack) return;
            if (!audio.Playing) { PlaySelected(); return; }
            audio.Pause();
            NotifyPlayback();
        }

        public AmbientSounds() {
            UI.Window(this,"Sons ambientes",new Size(420,235),new Size(385,252));
            var grid = UI.Grid();
            Controls.Add(grid);
            for (int i = 1; i < FocusAudio.Labels.Length; i++) track.Items.Add(FocusAudio.Labels[i]);
            track.SelectedIndex = 0;
            UI.Add(grid,UI.Label("Escolha um som",10),34);
            UI.Add(grid,track,38);
            UI.Add(grid,UI.Label("Volume",10),27);
            UI.Add(grid,volume,0);
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill };
            var play = UI.Button("Reproduzir",true);
            stop.Enabled = false;
            play.Click += delegate { PlaySelected(); };
            stop.Click += delegate { audio.Dispose(); hasTrack = false; NotifyPlayback(); };
            track.SelectedIndexChanged += delegate {
                if (audio.Playing) PlaySelected();
                else if (hasTrack) { audio.Dispose(); hasTrack = false; NotifyPlayback(); }
            };
            volume.Scroll += delegate { audio.SetVolume(volume.Value); };
            audio.Failed += delegate {
                hasTrack = false;
                NotifyPlayback();
                MessageBox.Show(this,"Não foi possível reproduzir este som.",Text);
            };
            row.Controls.Add(play); row.Controls.Add(stop);
            UI.AddActionRow(grid,row);
            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (args.CloseReason != CloseReason.UserClosing) return;
                args.Cancel = true;
                Hide();
            };
        }

        protected override void Dispose(bool disposing) {
            if (disposing) audio.Dispose();
            base.Dispose(disposing);
        }
    }
}
