using System;
using System.Drawing;
using System.IO;
using System.Media;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Windows.Media;

namespace RitmoFoco {
    internal sealed class MixPreset {
        public readonly string Name;
        readonly int[] channels;
        readonly int master;

        public MixPreset(string name, int rain, int ocean, int birds, int fire, int piano, int master = 100) {
            Name = name;
            channels = new[] { rain, ocean, birds, fire, piano };
            this.master = SoundSettings.Clamp(master);
        }

        public SoundSettings CreateSettings(bool chimeEnabled) {
            var settings = new SoundSettings { MasterVolume = master, ChimeEnabled = chimeEnabled };
            for (int i = 0; i < FocusAudio.TrackCount; i++) settings.Channels[i] = SoundSettings.Clamp(channels[i]);
            return settings;
        }
    }

    internal static class FocusChime {
        static readonly object sync = new object();
        static byte[] cachedWav;
        static MemoryStream chimeStream;
        static SoundPlayer chimePlayer;

        internal static byte[] BuildWav() {
            const int sampleRate = 44100;
            const int sampleCount = 50715; // ~1.15s
            const int dataSize = sampleCount * 2;
            var buffer = new byte[44 + dataSize];
            using (var stream = new MemoryStream(buffer))
            using (var writer = new BinaryWriter(stream, Encoding.ASCII)) {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + dataSize);
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(sampleRate);
                writer.Write(sampleRate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(dataSize);

                const double twoPi = 2.0 * Math.PI;
                for (int i = 0; i < sampleCount; i++) {
                    double t = i / (double)sampleRate;
                    double env1 = t < 0.015 ? t / 0.015 : 1.0;
                    double note1 = env1 * Math.Exp(-t * 4.5) *
                        (Math.Sin(twoPi * 523.25 * t) + 0.28 * Math.Sin(twoPi * 1046.5 * t));

                    double note2 = 0.0;
                    if (t >= 0.18) {
                        double t2 = t - 0.18;
                        double env2 = t2 < 0.015 ? t2 / 0.015 : 1.0;
                        note2 = env2 * Math.Exp(-t2 * 4.2) *
                            (Math.Sin(twoPi * 783.99 * t2) + 0.24 * Math.Sin(twoPi * 1567.98 * t2));
                    }

                    double mixed = 0.26 * (note1 + note2);
                    if (mixed > 1.0) mixed = 1.0;
                    else if (mixed < -1.0) mixed = -1.0;
                    writer.Write((short)Math.Round(mixed * 32767.0));
                }
            }
            return buffer;
        }

        internal static void Play() {
            try {
                lock (sync) {
                    if (chimePlayer == null) {
                        if (cachedWav == null) cachedWav = BuildWav();
                        chimeStream = new MemoryStream(cachedWav, false);
                        chimePlayer = new SoundPlayer(chimeStream);
                        chimePlayer.Load();
                    }
                    chimePlayer.Play();
                }
            } catch (Exception) { }
        }
    }

    internal sealed class FocusAudio : IDisposable {
        internal static readonly string[] Labels = { "Silêncio", "Chuva leve", "Ondas do mar", "Pássaros", "Lareira", "Piano · Gymnopédie nº 1" };
        internal static readonly string[] ShortLabels = { "Silêncio", "Chuva leve", "Ondas do mar", "Pássaros", "Lareira", "Piano" };
        internal static readonly string[] Assets = { "", "rain", "ocean", "birds", "fire", "piano" };
        internal static readonly MixPreset[] Presets = {
            new MixPreset("Chuva na cabana", 45, 0, 0, 30, 0),
            new MixPreset("Manhã calma", 0, 0, 35, 0, 30),
            new MixPreset("Foco profundo", 30, 40, 0, 0, 0),
            new MixPreset("Noite tranquila", 0, 0, 0, 35, 25)
        };
        internal const int TrackCount = 5;
        internal const int DefaultTrackVolume = 35;

        readonly MediaPlayer[] players = new MediaPlayer[TrackCount];
        readonly string[] files = new string[TrackCount];
        readonly SoundSettings mix = new SoundSettings();

        public bool Playing { get; private set; }
        public bool Active { get; private set; }
        public bool HasSound { get { return mix.HasSound; } }
        public SoundSettings CurrentMix { get { return mix.Clone(); } }

        public event Action Failed;
        public event Action StateChanged;

        internal MediaPlayer GetPlayer(int channel) {
            return channel >= 0 && channel < TrackCount ? players[channel] : null;
        }

        public void ApplyMix(SoundSettings settings, bool play) {
            mix.CopyFrom(settings);
            if (!mix.HasSound) {
                StopInternal(true);
                return;
            }
            if (!play) {
                CloseAllChannels();
                Playing = false;
                Active = false;
                NotifyStateChanged();
                return;
            }
            Active = true;
            Playing = true;
            for (int i = 0; i < TrackCount; i++) {
                if (mix.Channels[i] > 0) EnsureOpenAndPlay(i);
                else CloseChannel(i);
            }
            NotifyStateChanged();
        }

        public void SetChannelVolume(int channel, int volume) {
            if (channel < 0 || channel >= TrackCount) return;
            volume = SoundSettings.Clamp(volume);
            bool wasActive = Active;
            bool wasPlaying = Playing;
            mix.Channels[channel] = volume;
            if (volume == 0) {
                CloseChannel(channel);
                if (!mix.HasSound) {
                    Playing = false;
                    Active = false;
                }
                NotifyStateChanged();
                return;
            }
            if (wasPlaying || !wasActive) {
                Active = true;
                Playing = true;
                for (int i = 0; i < TrackCount; i++) {
                    if (mix.Channels[i] > 0) EnsureOpenAndPlay(i);
                }
            } else if (players[channel] != null) {
                players[channel].Volume = mix.EffectiveVolume(channel);
            }
            NotifyStateChanged();
        }

        public void SetMasterVolume(int volume) {
            mix.MasterVolume = SoundSettings.Clamp(volume);
            for (int i = 0; i < TrackCount; i++) {
                if (players[i] != null) players[i].Volume = mix.EffectiveVolume(i);
            }
            NotifyStateChanged();
        }

        public void SetChimeEnabled(bool enabled) {
            mix.ChimeEnabled = enabled;
            NotifyStateChanged();
        }

        public void Play() {
            if (!mix.HasSound) return;
            Active = true;
            Playing = true;
            for (int i = 0; i < TrackCount; i++) {
                if (mix.Channels[i] > 0) EnsureOpenAndPlay(i);
            }
            NotifyStateChanged();
        }

        public void Play(int track, int volume) {
            if (track <= 0 || track > TrackCount) {
                Clear();
                return;
            }
            var settings = new SoundSettings();
            settings.Channels[track - 1] = SoundSettings.Clamp(volume);
            ApplyMix(settings, true);
        }

        public void Pause() {
            Playing = false;
            for (int i = 0; i < TrackCount; i++) {
                if (players[i] != null) players[i].Pause();
            }
            NotifyStateChanged();
        }

        public void Stop() {
            StopInternal(true);
        }

        public void Clear() {
            mix.Clear();
            StopInternal(true);
        }

        void StopInternal(bool notify) {
            Playing = false;
            Active = false;
            CloseAllChannels();
            if (notify) NotifyStateChanged();
        }

        void EnsureOpenAndPlay(int channel) {
            try {
                if (players[channel] == null) {
                    string tempFile = Path.Combine(Path.GetTempPath(), "RitmoFoco-" + Guid.NewGuid().ToString("N") + ".mp3");
                    using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(Assets[channel + 1] + ".mp3"))
                    using (var output = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        resource.CopyTo(output);
                    files[channel] = tempFile;
                    var opened = new MediaPlayer();
                    players[channel] = opened;
                    int index = channel;
                    opened.MediaEnded += delegate(object sender, EventArgs e) {
                        if (sender != players[index] || !Playing) return;
                        opened.Position = TimeSpan.Zero;
                        opened.Play();
                    };
                    opened.MediaFailed += delegate {
                        if (players[index] == opened) ReportChannelFailure(index);
                    };
                    opened.Open(new Uri(tempFile));
                }
                players[channel].Volume = mix.EffectiveVolume(channel);
                players[channel].Play();
            } catch (Exception) {
                ReportChannelFailure(channel);
            }
        }

        void ReportChannelFailure(int channel) {
            CloseChannel(channel);
            mix.Channels[channel] = 0;
            if (!mix.HasSound) {
                Playing = false;
                Active = false;
            }
            NotifyStateChanged();
            if (Failed != null) Failed();
        }

        void CloseChannel(int channel) {
            var previous = players[channel];
            players[channel] = null;
            if (previous != null) previous.Close();
            if (files[channel] != null) {
                try { File.Delete(files[channel]); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                files[channel] = null;
            }
        }

        void CloseAllChannels() {
            for (int i = 0; i < TrackCount; i++) CloseChannel(i);
        }

        void NotifyStateChanged() {
            if (StateChanged != null) StateChanged();
        }

        public void Dispose() {
            StopInternal(false);
        }
    }

    internal sealed class SoundSettings {
        public int MasterVolume = 100;
        public bool ChimeEnabled = true;
        public readonly int[] Channels = new int[FocusAudio.TrackCount];

        public bool HasSound {
            get {
                for (int i = 0; i < Channels.Length; i++) {
                    if (Channels[i] > 0) return true;
                }
                return false;
            }
        }

        public int ActiveCount {
            get {
                int count = 0;
                for (int i = 0; i < Channels.Length; i++) {
                    if (Channels[i] > 0) count++;
                }
                return count;
            }
        }

        public static int Clamp(int value) {
            return value < 0 ? 0 : value > 100 ? 100 : value;
        }

        public double EffectiveVolume(int channel) {
            if (channel < 0 || channel >= Channels.Length) return 0;
            return (Clamp(Channels[channel]) / 100.0) * (Clamp(MasterVolume) / 100.0);
        }

        public SoundSettings Clone() {
            var copy = new SoundSettings { MasterVolume = Clamp(MasterVolume), ChimeEnabled = ChimeEnabled };
            for (int i = 0; i < Channels.Length; i++) copy.Channels[i] = Clamp(Channels[i]);
            return copy;
        }

        public void CopyFrom(SoundSettings other) {
            if (other == null) {
                MasterVolume = 100;
                ChimeEnabled = true;
                Clear();
                return;
            }
            MasterVolume = Clamp(other.MasterVolume);
            ChimeEnabled = other.ChimeEnabled;
            for (int i = 0; i < Channels.Length; i++) Channels[i] = Clamp(other.Channels[i]);
        }

        public void Clear() {
            for (int i = 0; i < Channels.Length; i++) Channels[i] = 0;
        }

        public string Summary(bool includeMaster = false) {
            int first = -1, second = -1, count = 0;
            for (int i = 0; i < Channels.Length; i++) {
                if (Channels[i] <= 0) continue;
                if (first < 0) first = i;
                else if (second < 0) second = i;
                count++;
            }
            if (count == 0) return FocusAudio.Labels[0];
            string baseText = count == 1 ? FocusAudio.Labels[first + 1]
                : count == 2 ? FocusAudio.ShortLabels[first + 1] + " + " + FocusAudio.ShortLabels[second + 1]
                : count + " sons";
            return includeMaster ? baseText + " · " + Clamp(MasterVolume) + "%" : baseText;
        }

        public static SoundSettings Load(string path) {
            var settings = new SoundSettings();
            if (string.IsNullOrEmpty(path)) return settings;
            try {
                if (!File.Exists(path)) return settings;
                var fields = File.ReadAllLines(path, Encoding.UTF8);
                if (fields.Length > 0 && fields[0].Trim() == "mix-v1") {
                    for (int i = 1; i < fields.Length; i++) {
                        int eq = fields[i].IndexOf('=');
                        if (eq <= 0) continue;
                        string key = fields[i].Substring(0, eq).Trim();
                        string raw = fields[i].Substring(eq + 1).Trim();
                        int level;
                        if (key == "chime") {
                            settings.ChimeEnabled = raw != "0";
                            continue;
                        }
                        if (!int.TryParse(raw, out level) || level < 0 || level > 100) continue;
                        if (key == "master") {
                            settings.MasterVolume = level;
                            continue;
                        }
                        for (int c = 0; c < FocusAudio.TrackCount; c++) {
                            if (key == FocusAudio.Assets[c + 1]) {
                                settings.Channels[c] = level;
                                break;
                            }
                        }
                    }
                    return settings;
                }
                int index, legacyLevel;
                if (fields.Length == 2 && int.TryParse(fields[0], out index) && index >= 0 && index < FocusAudio.Labels.Length &&
                    int.TryParse(fields[1], out legacyLevel) && legacyLevel >= 0 && legacyLevel <= 100) {
                    if (index > 0) settings.Channels[index - 1] = legacyLevel;
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return settings;
        }

        public void Save(string path) {
            if (string.IsNullOrEmpty(path)) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var lines = new string[FocusAudio.TrackCount + 3];
                lines[0] = "mix-v1";
                lines[1] = "master=" + Clamp(MasterVolume);
                lines[2] = "chime=" + (ChimeEnabled ? "1" : "0");
                for (int i = 0; i < FocusAudio.TrackCount; i++) {
                    lines[i + 3] = FocusAudio.Assets[i + 1] + "=" + Clamp(Channels[i]);
                }
                File.WriteAllLines(path, lines, Encoding.UTF8);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class AmbientSounds : Form {
        readonly FocusAudio audio;
        readonly bool ownsAudio;
        readonly bool modalMode;
        readonly Action onMixChanged;
        readonly CheckBox[] checks = new CheckBox[FocusAudio.TrackCount];
        readonly TrackBar[] sliders = new TrackBar[FocusAudio.TrackCount];
        readonly Label[] levels = new Label[FocusAudio.TrackCount];
        readonly int[] remembered = new int[FocusAudio.TrackCount];
        readonly TrackBar masterSlider = new TrackBar { Minimum = 0, Maximum = 100, Value = 100, TickStyle = TickStyle.None, AutoSize = false, Height = 30, Dock = DockStyle.Fill, AccessibleName = "Volume geral" };
        readonly Label masterLevel = new Label { Text = "100%", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = UI.Muted };
        readonly CheckBox chimeCheck = new CheckBox { Text = "Aviso sonoro ao concluir foco ou pausa", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 0, 4), AccessibleName = "Aviso sonoro ao concluir foco ou pausa" };
        readonly Button playPause;
        readonly Button clearButton = UI.Button("Silenciar tudo");
        bool updating;

        internal bool Playing { get { return audio.Playing; } }
        internal string CurrentSound { get { return audio.Active && audio.HasSound ? audio.CurrentMix.Summary() : null; } }
        internal event Action PlaybackChanged;

        internal static bool EditMix(IWin32Window owner, SoundSettings initial, out SoundSettings result) {
            using (var dialog = new AmbientSounds(initial)) {
                if (dialog.ShowDialog(owner) == DialogResult.OK) {
                    result = dialog.audio.CurrentMix;
                    return true;
                }
                result = null;
                return false;
            }
        }

        public AmbientSounds() : this(null, null, false, null) { }

        public AmbientSounds(FocusAudio sharedAudio, Action onMixChanged = null)
            : this(sharedAudio, onMixChanged, false, null) { }

        internal AmbientSounds(SoundSettings initial)
            : this(null, null, true, initial) { }

        AmbientSounds(FocusAudio sharedAudio, Action onMixChanged, bool modal, SoundSettings initial) {
            ownsAudio = sharedAudio == null;
            audio = sharedAudio ?? new FocusAudio();
            modalMode = modal;
            this.onMixChanged = onMixChanged;
            for (int i = 0; i < FocusAudio.TrackCount; i++) remembered[i] = FocusAudio.DefaultTrackVolume;

            UI.Window(this, "Mixer de sons", new Size(595, 525), new Size(575, 515));
            var grid = UI.Grid();
            Controls.Add(grid);
            UI.Add(grid, UI.Label("Combine os sons e ajuste o volume de cada faixa.", 10), 26);

            var presetCaption = UI.Label("Combinações prontas", 9);
            presetCaption.ForeColor = UI.Muted;
            UI.Add(grid, presetCaption, 22);
            var presetRow = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
            for (int p = 0; p < FocusAudio.Presets.Length; p++) {
                MixPreset preset = FocusAudio.Presets[p];
                var presetButton = UI.Button(preset.Name);
                presetButton.Padding = new Padding(9, 4, 9, 4);
                presetButton.Click += delegate {
                    audio.ApplyMix(preset.CreateSettings(audio.CurrentMix.ChimeEnabled), true);
                    SaveIfNeeded();
                };
                presetRow.Controls.Add(presetButton);
            }
            UI.AddActionRow(grid, presetRow);

            var mixer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            mixer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
            mixer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            mixer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));

            for (int i = 0; i < FocusAudio.TrackCount; i++) {
                int index = i;
                var check = new CheckBox {
                    Text = FocusAudio.Labels[i + 1],
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, 4, 6, 4),
                    AccessibleName = FocusAudio.Labels[i + 1]
                };
                var slider = new TrackBar {
                    Minimum = 0,
                    Maximum = 100,
                    TickStyle = TickStyle.None,
                    AutoSize = false,
                    Height = 30,
                    Dock = DockStyle.Fill,
                    AccessibleName = "Volume de " + FocusAudio.Labels[i + 1]
                };
                var level = new Label {
                    Text = "0%",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleRight,
                    ForeColor = UI.Muted
                };
                checks[i] = check;
                sliders[i] = slider;
                levels[i] = level;

                check.CheckedChanged += delegate {
                    if (updating) return;
                    int next = check.Checked ? Math.Max(1, remembered[index]) : 0;
                    audio.SetChannelVolume(index, next);
                    SaveIfNeeded();
                };
                slider.Scroll += delegate {
                    if (updating) return;
                    if (slider.Value > 0) remembered[index] = slider.Value;
                    audio.SetChannelVolume(index, slider.Value);
                    SaveIfNeeded();
                };

                int row = mixer.RowCount++;
                mixer.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                mixer.Controls.Add(check, 0, row);
                mixer.Controls.Add(slider, 1, row);
                mixer.Controls.Add(level, 2, row);
            }

            var separator = new Panel { Dock = DockStyle.Fill, Height = 1, BackColor = UI.Border, Margin = new Padding(0, 7, 0, 7) };
            int sepRow = mixer.RowCount++;
            mixer.RowStyles.Add(new RowStyle(SizeType.Absolute, 15));
            mixer.Controls.Add(separator, 0, sepRow);
            mixer.SetColumnSpan(separator, 3);

            var masterText = new Label {
                Text = "Volume geral",
                Font = new Font("Segoe UI Semibold", 10),
                ForeColor = UI.Ink,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 6, 4)
            };
            masterSlider.Scroll += delegate {
                if (updating) return;
                audio.SetMasterVolume(masterSlider.Value);
                SaveIfNeeded();
            };
            int masterRow = mixer.RowCount++;
            mixer.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            mixer.Controls.Add(masterText, 0, masterRow);
            mixer.Controls.Add(masterSlider, 1, masterRow);
            mixer.Controls.Add(masterLevel, 2, masterRow);

            UI.Add(grid, mixer, 0);

            chimeCheck.CheckedChanged += delegate {
                if (updating) return;
                audio.SetChimeEnabled(chimeCheck.Checked);
                SaveIfNeeded();
            };
            UI.Add(grid, chimeCheck, 30);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = modalMode ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
            playPause = UI.Button("Reproduzir", !modalMode);
            playPause.Click += delegate {
                if (!audio.HasSound) return;
                if (audio.Playing) audio.Pause();
                else audio.Play();
            };
            clearButton.Click += delegate {
                audio.Clear();
                SaveIfNeeded();
            };

            if (modalMode) {
                var apply = UI.Button("Aplicar", true);
                apply.DialogResult = DialogResult.OK;
                var cancel = UI.Button("Cancelar");
                cancel.DialogResult = DialogResult.Cancel;
                actions.Controls.Add(apply);
                actions.Controls.Add(cancel);
                actions.Controls.Add(clearButton);
                actions.Controls.Add(playPause);
                AcceptButton = apply;
                CancelButton = cancel;
            } else {
                actions.Controls.Add(playPause);
                actions.Controls.Add(clearButton);
            }
            UI.AddActionRow(grid, actions);

            audio.StateChanged += OnAudioStateChanged;
            if (ownsAudio) audio.Failed += OnAudioFailed;

            if (modalMode && initial != null) {
                for (int i = 0; i < FocusAudio.TrackCount; i++) {
                    if (initial.Channels[i] > 0) remembered[i] = initial.Channels[i];
                }
                audio.ApplyMix(initial, false);
            } else {
                var current = audio.CurrentMix;
                for (int i = 0; i < FocusAudio.TrackCount; i++) {
                    if (current.Channels[i] > 0) remembered[i] = current.Channels[i];
                }
            }
            SyncFromAudio();

            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (modalMode || args.CloseReason != CloseReason.UserClosing) return;
                args.Cancel = true;
                Hide();
            };
        }

        internal void TogglePlayback() {
            if (!audio.Active || !audio.HasSound) return;
            if (audio.Playing) audio.Pause();
            else audio.Play();
        }

        void OnAudioStateChanged() {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired) {
                BeginInvoke(new Action(OnAudioStateChanged));
                return;
            }
            SyncFromAudio();
            if (PlaybackChanged != null) PlaybackChanged();
        }

        void OnAudioFailed() {
            if (IsDisposed || Disposing) return;
            MessageBox.Show(this, "Não foi possível reproduzir este som.", Text);
        }

        void SaveIfNeeded() {
            if (onMixChanged != null) onMixChanged();
        }

        void SyncFromAudio() {
            updating = true;
            try {
                var current = audio.CurrentMix;
                for (int i = 0; i < FocusAudio.TrackCount; i++) {
                    int val = current.Channels[i];
                    if (val > 0) remembered[i] = val;
                    checks[i].Checked = val > 0;
                    sliders[i].Value = val;
                    levels[i].Text = val + "%";
                }
                masterSlider.Value = current.MasterVolume;
                masterLevel.Text = current.MasterVolume + "%";
                chimeCheck.Checked = current.ChimeEnabled;
                bool hasSound = current.HasSound;
                playPause.Enabled = hasSound;
                clearButton.Enabled = hasSound;
                playPause.Text = audio.Playing ? "Pausar" : (modalMode ? "Ouvir" : "Reproduzir");
            } finally {
                updating = false;
            }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                audio.StateChanged -= OnAudioStateChanged;
                if (ownsAudio) {
                    audio.Failed -= OnAudioFailed;
                    audio.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
