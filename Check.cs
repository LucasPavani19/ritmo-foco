using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace RitmoFoco {
    internal class Check {
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
        [DllImport("shcore.dll")] static extern int GetProcessDpiAwareness(IntPtr process, out int awareness);
        static int DpiAwareness() {
            int awareness;
            Marshal.ThrowExceptionForHR(GetProcessDpiAwareness(IntPtr.Zero,out awareness));
            return awareness;
        }
        static void Assert(bool valid,string s) { if (!valid) throw new Exception(s); Console.WriteLine("OK " + s); }
        static void CheckConnection() {
            using (var input = new MemoryStream())
            using (var output = new MemoryStream()) {
                var send = new BinaryWriter(input);
                foreach (var command in new[] { "--iniciar teste", "--liberar teste", "--iniciar teste" }) {
                    byte[] data = Encoding.ASCII.GetBytes(command);
                    send.Write(data.Length); send.Write(data);
                }
                input.Position = 0;
                int calls = 0;
                int code = Autorizacao.Serve(new BinaryReader(input), new BinaryWriter(output), delegate(string[] parts) {
                    calls++; return parts[0] == "--iniciar" ? 12 : 0;
                });
                output.Position = 0;
                var reply = new BinaryReader(output);
                Assert(code == 0 && calls == 3 && reply.ReadInt32() == 12 && reply.ReadInt32() == 0 && reply.ReadInt32() == 12,
                    "Three operations share one connection, which exits on close");
            }
            using (var invalid = new MemoryStream(BitConverter.GetBytes(int.MaxValue)))
                Assert(Autorizacao.Serve(new BinaryReader(invalid), new BinaryWriter(Stream.Null), null) == 10, "Reject oversized request");
        }
        static void CheckSessionLayout() {
            var active = new Session { Id = Guid.NewGuid().ToString("N"), End = DateTime.UtcNow.AddMinutes(10), Sites = new[] {"youtube.com"} };
            using (var form = new Dashboard(delegate { return 0; }, () => active)) {
                form.Opacity = 0;
                form.Show();
                var grid = (TableLayoutPanel)form.Controls[0];
                foreach (var size in new[] {form.Size,form.MinimumSize}) {
                    form.Size = size;
                    form.PerformLayout();
                    foreach (var title in new[] {"Adicionar sites…","+5 min","+10 min","+15 min"}) {
                        var button = grid.Controls.OfType<FlowLayoutPanel>()
                            .SelectMany(row => row.Controls.OfType<Button>()).Single(item => item.Text == title);
                        Assert(button.Visible && button.Parent.ClientRectangle.Contains(button.Bounds)
                            && button.Height >= button.GetPreferredSize(System.Drawing.Size.Empty).Height,
                            "Active button fits at " + size.Width + "x" + size.Height + ": " + title);
                    }
                }
                var floating = Application.OpenForms.OfType<FloatingClock>().Single();
                form.WindowState = FormWindowState.Minimized;
                Application.DoEvents();
                Assert(floating.Visible,"The floating timer stays visible when the main window is minimized");
                floating.Close();
                Assert(!floating.Visible && !floating.IsDisposed,"Closing the floating timer only hides it");
                form.WindowState = FormWindowState.Normal;
                var showClock = grid.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<Button>())
                    .Single(button => button.Text == "Mostrar cronômetro");
                showClock.PerformClick();
                Assert(floating.Visible,"The floating timer can be shown again from the main window");
            }
        }
        static void CheckActionRows() {
            using (var dashboard = new Dashboard(delegate { return 0; }, () => null))
            using (var addSites = new AddSites(new[] {"youtube.com"}))
            using (var manage = new ProfilesDialog(
                new ProfileStore(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"profiles.xml")),
                Guid.Empty,"youtube.com",45)) {
                foreach (var form in new Form[] { dashboard,addSites,manage }) {
                    form.Opacity = 0; form.Show(); form.Size = form.MinimumSize; form.PerformLayout();
                    var grid = (TableLayoutPanel)form.Controls[0];
                    var rows = grid.Controls.OfType<FlowLayoutPanel>().Where(row => row.Visible).ToArray();
                    if (form == dashboard) {
                        var duration = rows.Single(row => row.Controls.OfType<NumericUpDown>().Any());
                        var minutes = duration.Controls.OfType<NumericUpDown>().Single();
                        var indefinite = duration.Controls.OfType<CheckBox>().Single();
                        Assert(duration.Controls.OfType<Button>().Single(button => button.Visible).Text == "Iniciar foco avulso" &&
                            rows.Where(row => row != duration).SelectMany(row => row.Controls.OfType<Button>())
                                .Any(button => button.Visible && button.Text.Contains("25 min de foco / 5 min de pausa")),
                            "Ad hoc start uses its own duration row and Pomodoro shows its separate defaults");
                        Assert(duration.ClientRectangle.Contains(indefinite.Bounds) &&
                            Math.Abs((minutes.Top + minutes.Height / 2) - (indefinite.Top + indefinite.Height / 2)) <= 3,
                            "Duration and open-ended mode align at minimum window size");
                    }
                    foreach (var row in rows.Where(row => row.Controls.OfType<Button>().Any(button => button.Visible))) {
                        Assert(grid.RowStyles[grid.GetRow(row)].SizeType == SizeType.AutoSize,
                            form.Text + ": visible button row sizes to content");
                        foreach (var button in row.Controls.OfType<Button>().Where(item => item.Visible))
                            Assert(row.ClientRectangle.Contains(button.Bounds) && button.Height >= button.GetPreferredSize(System.Drawing.Size.Empty).Height,
                                form.Text + ": button fits at minimum size: " + button.Text);
                    }
                }
            }
        }
        static void CheckProfiles() {
            string folder = Path.Combine(Path.GetTempPath(),"RitmoFoco-test-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(folder,"profiles.xml");
            var store = new ProfileStore(path);
            try {
                Assert(store.Load().Length == 2,"Two editable starter profiles");
                var profile = new FocusProfile { Id = Guid.NewGuid(), Name = "Leitura", Minutes = 35, Sites = new[] {"instagram.com","example.org"} };
                store.Save(profile);
                var saved = new ProfileStore(path).Load().Single(item => item.Id == profile.Id);
                Assert(saved.Name == profile.Name && saved.Minutes == 35 && saved.Sites.SequenceEqual(profile.Sites),"Profile persists name, duration and domains");
                saved.Name = "Leitura e escrita"; store.Save(saved);
                Assert(store.Load().Count(item => item.Id == saved.Id) == 1,"Editing updates the existing profile");
                bool duplicate = false;
                try { store.Save(new FocusProfile { Id = Guid.NewGuid(), Name = "leitura e escrita", Minutes = 20, Sites = profile.Sites }); }
                catch (FormatException) { duplicate = true; }
                Assert(duplicate,"Reject duplicate profile names");
                using (var form = new Dashboard(delegate { return 0; }, () => null, store)) {
                    form.Opacity = 0; form.Show(); form.Size = form.MinimumSize; form.PerformLayout();
                    var grid = (TableLayoutPanel)form.Controls[0];
                    var picker = grid.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<ComboBox>()).Single();
                    var sites = grid.Controls.OfType<TextBox>().Single();
                    var minutes = grid.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<NumericUpDown>()).Single();
                    sites.Text = "avulsa.example"; minutes.Value = 55;
                    picker.SelectedItem = picker.Items.Cast<object>().Single(item => item.ToString() == saved.Name);
                    Assert(sites.Lines.SequenceEqual(saved.Sites) && minutes.Value == 35,"Selecting a profile fills the session draft");
                    sites.Text = "alterado.example";
                    picker.SelectedIndex = 0;
                    Assert(sites.Text == "avulsa.example" && minutes.Value == 55 && store.Load().Single(item => item.Id == saved.Id).Sites.SequenceEqual(saved.Sites),"Ad hoc draft restored without overwriting profile");
                }
                foreach (var item in store.Load()) store.Remove(item.Id);
                Assert(store.Load().Length == 0,"Deleted starter profiles do not reappear");
            } finally {
                File.Delete(path); File.Delete(path + ".lock");
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        }
        static void CheckChallengeSpace() {
            using (var form = new Challenge()) {
                form.Opacity = 0; form.Show();
                var grid = (TableLayoutPanel)form.Controls[0];
                var pad = grid.Controls.OfType<TypingPad>().Single();
                var status = grid.Controls.OfType<Label>().Last();
                var release = grid.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>()
                    .Single(button => button.Text == "Encerrar sessão");
                foreach (char key in "Eu") SendMessage(pad.Handle,0x102,(IntPtr)key,IntPtr.Zero);
                Assert(status.Text.Contains("Pressione Espaço") && !release.Enabled,"Space is explicitly identified");
                SendMessage(pad.Handle,0x102,(IntPtr)'r',IntPtr.Zero);
                Assert(pad.Position == 2,"Cannot skip the expected space");
                var space = Message.Create(pad.Handle,0x100,(IntPtr)Keys.Space,IntPtr.Zero);
                Assert(!pad.PreProcessMessage(ref space),"Space reaches the typing field as an input key");
                SendMessage(pad.Handle,0x102,(IntPtr)' ',IntPtr.Zero);
                Assert(pad.Position == 3 && status.Text.Contains("“r”"),"One space advances to the next word");
                SendMessage(pad.Handle,0x102,(IntPtr)' ',IntPtr.Zero);
                Assert(pad.Position == 3,"Extra space does not advance");
                SendMessage(pad.Handle,0x102,(IntPtr)'r',IntPtr.Zero);
                Assert(pad.Position == 4 && status.Text.Contains("“e”"),"Next letter appears after Eu r");
                foreach (char c in TypingPad.Passage.Substring(pad.Position)) pad.Type(c);
                Assert(form.Completed && release.Enabled && form.AcceptButton == release,"Complete challenge allows explicit confirmation");
                pad.Type('\b');
                Assert(!form.Completed && !release.Enabled && form.AcceptButton == form.CancelButton,"Editing the complete text revokes release");
            }
        }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        static int TestDialogChild(string[] args) {
            var owner = new Autorizacao.DashboardOwner(new IntPtr(long.Parse(args[1])),int.Parse(args[2]));
            var current = new Session { Id = "test", End = DateTime.UtcNow.AddSeconds(6) };
            bool visible = false, focused = false;
            using (var dialog = new Challenge()) {
                dialog.Shown += delegate {
                    dialog.BeginInvoke(new Action(delegate {
                        visible = dialog.Visible && dialog.WindowState == FormWindowState.Normal &&
                            GetWindow(dialog.Handle,4) == owner.Handle;
                        Console.WriteLine("Dialog foreground: " + (GetForegroundWindow() == dialog.Handle) +
                            ", active control: " + (dialog.ActiveControl == null ? "none" : dialog.ActiveControl.GetType().Name));
                        focused = GetForegroundWindow() == dialog.Handle &&
                            dialog.ActiveControl is TypingPad;
                        dialog.DialogResult = DialogResult.Cancel;
                    }));
                };
                if (dialog.ShowForSession(owner,current.Id,() => current)) return 3;
            }
            Console.WriteLine("Dialog visible with owner: " + visible + ", foreground and typing focus: " + focused);
            return !visible ? 4 : !focused ? 5 : 0;
        }

        static void CheckReleaseDialog() {
            using (var parent = new Form { Text = "Ritmo Foco · teste de janela", ShowInTaskbar = true }) {
                var start = new Button { Dock = DockStyle.Fill, Text = "Testar abertura da frase" };
                parent.Controls.Add(start);
                bool clicked = false;
                start.Click += delegate { clicked = true; };
                parent.Show();
                var timeout = Stopwatch.StartNew();
                while (parent.Visible && !clicked && timeout.ElapsedMilliseconds < 240000) {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(15);
                }
                if (!clicked) throw new TimeoutException("Clique no botão de teste para simular uma solicitação do usuário.");
                string args = "--dialog " + parent.Handle.ToInt64() + " " + Process.GetCurrentProcess().Id;
                using (var child = Process.Start(new ProcessStartInfo(Application.ExecutablePath,args) { UseShellExecute = false })) {
                    Console.WriteLine("Owner foreground: " + (GetForegroundWindow() == parent.Handle) + ", handoff: " + Autorizacao.AllowSetForegroundWindow((uint)child.Id));
                    var wait = Stopwatch.StartNew();
                    while (!child.HasExited && wait.ElapsedMilliseconds < 10000) {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(15);
                    }
                    Assert(child.HasExited && child.ExitCode == 0,"Cross-process dialog opens in front with the typing pad focused");
                }
                using (var dialog = new Challenge()) {
                    var expired = new Session { Id = "expired", End = DateTime.UtcNow.AddSeconds(-1) };
                    Assert(!dialog.ShowForSession(parent,expired.Id,() => expired),"Challenge closes safely when session expires");
                }
            }
        }

        static void CheckPrivilegedRelease() {
            var now = DateTime.UtcNow;
            var active = new Session { Id = Guid.NewGuid().ToString("N"), End = now.AddMinutes(5) };
            int checks = 0;
            Assert(Session.ConfirmStop(active,active.Id,now,() => { checks++; return false; }) == 15 && checks == 1,
                "Active session requires confirmation at the privileged boundary");
            Assert(Session.ConfirmStop(active,active.Id,now,() => true) == 0,"Privileged confirmation allows early release");
            Assert(Session.ConfirmStop(active,Guid.NewGuid().ToString("N"),now,() => { throw new Exception(); }) == 14,
                "A request for a stale session never opens the challenge");
            Assert(Session.ConfirmStop(active,active.Id,active.End,() => { throw new Exception(); }) == 0,
                "An expired session does not need any challenge");
            Assert(!Program.InstalledPath(Application.ExecutablePath),"An executable in the build folder cannot act as the installed broker");
        }
        static void CheckGuidedTrial() {
            string[] sites = { "youtube.com", "instagram.com" };
            using (var preview = new TrialPreview(sites)) {
                preview.Opacity = 0; preview.Show(); preview.Size = preview.MinimumSize; preview.PerformLayout();
                var grid = (TableLayoutPanel)preview.Controls[0];
                var list = grid.Controls.OfType<ComboBox>().Single();
                Assert(list.Items.Cast<string>().SequenceEqual(sites) && preview.SelectedDomain == sites[0],
                    "Instant test uses the current site list");
                list.SelectedIndex = 1;
                Assert(preview.SelectedDomain == sites[1],"Instant test supports choosing a site");
                foreach (var button in grid.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>())
                    Assert(button.Parent.ClientRectangle.Contains(button.Bounds),"Preview button fits at minimum size: " + button.Text);
            }
            using (var floating = new FloatingClock()) {
                floating.Opacity = 0; floating.Show();
                floating.UpdateDisplay("00:01:00","Tempo de foco restante");
                var clock = ((TableLayoutPanel)floating.Controls[0]).Controls.OfType<Label>().First();
                Assert(floating.TopMost && !floating.ShowInTaskbar && clock.Text == "00:01:00","Floating timer shows remaining time above other windows");
            }
        }
        static void CheckPomodoro() {
            var start = DateTime.UtcNow;
            var cycle = new PomodoroCycle(25,5,2,new[] {"youtube.com"});
            var focus = new Session { Id = "one", Sites = new[] {"youtube.com","example.org"}, End = start.AddMinutes(25) };
            cycle.Started(focus);
            cycle.Observe(focus,focus.End.AddSeconds(12));
            Assert(cycle.Phase == PomodoroPhase.Focus && cycle.Completed == 0,"Pomodoro waits if expired block remains active");
            var release = focus.End.AddSeconds(15);
            cycle.Observe(null,release);
            Assert(cycle.Phase == PomodoroPhase.Decision,"No automatic break before user choice");
            cycle.Decide(true,release.AddSeconds(30));
            Assert(cycle.Phase == PomodoroPhase.Break && cycle.BreakEnd == release.AddSeconds(30).AddMinutes(5)
                && cycle.Sites.SequenceEqual(focus.Sites),"Pause starts on release and keeps the chosen sites for next block");
            cycle.Observe(null,cycle.BreakEnd);
            Assert(cycle.Phase == PomodoroPhase.Ready,"Next focus needs explicit start");
            focus.End = cycle.BreakEnd.AddMinutes(25); focus.Id = "two";
            cycle.Started(focus); cycle.Observe(null,focus.End);
            cycle.Decide(false,focus.End);
            Assert(cycle.Phase == PomodoroPhase.Complete && cycle.Completed == 2,"Final block finishes without another pause");
            cycle = new PomodoroCycle(25,5,2,focus.Sites);
            cycle.Started(focus); cycle.Observe(null,focus.End.AddMinutes(-1));
            Assert(cycle.Phase == PomodoroPhase.Interrupted && cycle.Completed == 0,"Early release does not complete a block");
            cycle = new PomodoroCycle(25,5,2,focus.Sites);
            cycle.Started(focus);
            focus.End = focus.End.AddMinutes(10);
            cycle.Observe(focus,start);
            cycle.Observe(null,focus.End);
            Assert(cycle.BlockMinutes == 35,"Notification includes focus extensions");
            cycle.Decide(false,focus.End);
            Assert(cycle.Phase == PomodoroPhase.Ready,"Skipping rest returns to next focus");
            foreach (var asset in FocusAudio.Assets.Skip(1)) {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(asset + ".mp3"))
                    Assert(stream != null && stream.Length > 1000000,"Offline track present: " + asset);
            }
            using (var dialog = new PomodoroDialog(focus.Sites)) {
                dialog.Opacity = 0; dialog.Show(); dialog.Size = dialog.MinimumSize; dialog.PerformLayout();
                var grid = (TableLayoutPanel)dialog.Controls[0];
                var button = grid.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<Button>())
                    .Single(item => item.Text == "Iniciar Pomodoro");
                Assert(dialog.Plan.FocusMinutes == 25 && dialog.Plan.BreakMinutes == 5 && dialog.Plan.Total == 4
                    && button.Parent.ClientRectangle.Contains(button.Bounds),"Pomodoro setup defaults and minimum layout");
            }
        }
        [STAThread] static void Main(string[] args) {
            if (args.Length == 3 && args[0] == "--dialog") {
                Environment.ExitCode = TestDialogChild(args);
                return;
            }
            if (args.Length == 1 && args[0] == "--focus") { CheckReleaseDialog(); return; }
            if (args.Length == 1 && args[0] == "--audio") {
                int awareness = DpiAwareness();
                using (var owner = new Dashboard(delegate { return 0; }, () => null))
                using (var playerWindow = new AmbientSounds())
                using (var sound = new FocusAudio()) {
                    owner.Opacity = playerWindow.Opacity = 0;
                    owner.Show();
                    playerWindow.Show(owner);
                    var originalBounds = playerWindow.Bounds;
                    var ownerBounds = owner.Bounds;
                    var buttons = ((TableLayoutPanel)playerWindow.Controls[0]).Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().ToArray();
                    buttons.Single(button => button.Text == "Reproduzir").PerformClick();
                    var waitForPlayback = Stopwatch.StartNew();
                    while (waitForPlayback.ElapsedMilliseconds < 500) {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(20);
                    }
                    Assert(buttons.Single(button => button.Text == "Parar").Enabled && owner.Bounds == ownerBounds &&
                        playerWindow.Bounds == originalBounds && DpiAwareness() == awareness,
                        "Clicking Reproduzir preserves both window bounds and DPI mode");
                    playerWindow.Close();
                    playerWindow.TogglePlayback();
                    Assert(!playerWindow.Playing && playerWindow.CurrentSound == FocusAudio.Labels[1],"Hidden ambient player can pause");
                    playerWindow.TogglePlayback();
                    Assert(playerWindow.Playing && playerWindow.CurrentSound == FocusAudio.Labels[1],"Hidden ambient player can resume the same track");
                    playerWindow.Show();
                    buttons.Single(button => button.Text == "Parar").PerformClick();
                    Assert(playerWindow.CurrentSound == null,"Stopping clears the active sound");
                    bool failed = false;
                    sound.Failed += delegate { failed = true; };
                    for (int i = 1; i < FocusAudio.Assets.Length; i++) {
                        sound.Play(i,0);
                        var player = (System.Windows.Media.MediaPlayer)typeof(FocusAudio).GetField("player",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(sound);
                        var wait = Stopwatch.StartNew();
                        while (!failed && wait.ElapsedMilliseconds < 6000 && player.Position.TotalMilliseconds < 100) {
                            Application.DoEvents(); System.Threading.Thread.Sleep(20);
                        }
                        Assert(DpiAwareness() == awareness && playerWindow.Bounds == originalBounds && owner.Bounds == ownerBounds,
                            "Playback keeps DPI mode and window size for " + FocusAudio.Assets[i]);
                        Assert(!failed && player.NaturalDuration.HasTimeSpan && player.NaturalDuration.TimeSpan.TotalSeconds > 60 &&
                            player.Position.TotalMilliseconds >= 100,"Decoded and playing: " + FocusAudio.Assets[i]);
                        sound.Pause();
                        Assert(!sound.Playing,"Pause");
                        sound.Play(i,0);
                        Assert(sound.Playing,"Resume");
                    }
                }
                return;
            }
            var sampleFolder = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sampleFolder);
            try {
                foreach (string name in new[] { "profiles.xml","sites.txt","teste-guiado.txt","som-avulsa.txt","som-" + Guid.NewGuid().ToString("N") + ".txt","meu.txt" })
                    File.WriteAllText(Path.Combine(sampleFolder,name),"sample");
                using (var dialog = new Privacidade(sampleFolder,true)) {
                    Assert(dialog.Controls.Count > 0,"Privacy notice and CC0 credits initialize");
                }
                Privacidade.ClearPreferences(sampleFolder);
                Assert(Directory.GetFiles(sampleFolder).Length == 1 && File.Exists(Path.Combine(sampleFolder,"meu.txt")),"Privacy cleanup preserves unrelated files");
            } finally { Directory.Delete(sampleFolder,true); }
            using (var sounds = new AmbientSounds()) {
                sounds.Opacity = 0;
                sounds.Show();
                sounds.Close();
                Assert(!sounds.Visible && !sounds.IsDisposed,"Closing sound controls keeps the player available");
                sounds.Show();
                Assert(sounds.Visible,"Sound controls can be reopened");
            }
            foreach (var end in new[] { DateTime.UtcNow.AddMinutes(15), DateTime.MaxValue }) {
                var existing = new Session { Id = Guid.NewGuid().ToString("N"), End = end, Sites = new[] {"youtube.com","instagram.com"} };
                using (var reopened = new Dashboard((session,operation) => { throw new Exception("Reopening must not change the session"); }, () => existing)) {
                    reopened.Opacity = 0;
                    reopened.Show();
                    var layout = (TableLayoutPanel)reopened.Controls[0];
                    var banner = layout.Controls.OfType<TableLayoutPanel>().Single(item => item.Controls.OfType<Label>().Any(label => label.Text == "Sessão retomada"));
                    string details = string.Join(" ",banner.Controls.OfType<Label>().Select(label => label.Text));
                    Assert(layout.Controls.OfType<TextBox>().Single().Lines.SequenceEqual(existing.Sites) &&
                        details.Contains(existing.OpenEnded ? "encerre com a frase" : "Liberação às"),
                        "Reopened dashboard restores sites and release information");
                }
            }
            using (var challenge = new Challenge()) {
                Assert(challenge.AcceptButton == challenge.CancelButton && ((Button)challenge.AcceptButton).Text == "Continuar focando",
                    "Enter and Escape default to continuing focus");
            }
            foreach (int? duration in new int?[] { null, 25, 45 }) {
                using (var dialog = new StartConfirmation(duration,duration == 25)) {
                    dialog.Opacity = 0;
                    dialog.Show();
                    dialog.Size = dialog.MinimumSize;
                    dialog.PerformLayout();
                    var grid = (TableLayoutPanel)dialog.Controls[0];
                    var text = string.Join(" ",grid.Controls.OfType<Label>().Select(label => label.Text));
                    Assert(text.Contains(duration.HasValue ? duration.Value + " minutos" : "sem prazo") &&
                        text.Contains(TypingPad.Passage.Length + " caracteres") &&
                        text.Contains("colagem") && dialog.AcceptButton == dialog.CancelButton,
                        "Start confirmation discloses duration, manual typing and safe keyboard default");
                    foreach (var button in grid.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>())
                        Assert(button.Parent.ClientRectangle.Contains(button.Bounds),"Start confirmation button fits: " + button.Text);
                }
            }
            CheckConnection();
            CheckSessionLayout();
            CheckActionRows();
            CheckChallengeSpace();
            CheckPrivilegedRelease();
            CheckGuidedTrial();
            CheckPomodoro();
            CheckProfiles();
            var names = Session.Domains("YouTube.Com\r\nyoutube.com, notícias.com.br;forum.example.org");
            Assert(names.Length==3 && names[1].StartsWith("xn--"),"Domain normalization");
            Assert(Session.DomainLines("youtube.com\r\n\r\n instagram.com ").Length == 2,"One domain per line");
            bool mixed = false; try { Session.DomainLines("youtube.com,instagram.com"); } catch (FormatException) { mixed = true; }
            Assert(mixed,"Inline separators point users to separate lines");
            Assert(Session.Expand(names).Contains("m.youtube.com") && Session.Expand(names).Contains("www.forum.example.org"),"YouTube aliases and other sites");
            bool bad = false; try { Session.Domains("a.com/x"); } catch (FormatException) { bad=true; } Assert(bad,"Reject invalid domains");
            using(var pad=new TypingPad()) {
                var h=pad.Handle;
                SendMessage(h,0x302,IntPtr.Zero,IntPtr.Zero);
                Assert(pad.Position==0 && !pad.AllowDrop,"WM_PASTE has no effect and drop disabled");
                SendMessage(h,0x102,(IntPtr)'X',IntPtr.Zero); Assert(pad.Miss && pad.Position==0,"Incorrect key cannot advance");
                SendMessage(h,0x102,(IntPtr)'E',IntPtr.Zero); Assert(pad.Position==1,"Keyboard character advances");
                SendMessage(h,0x102,(IntPtr)8,IntPtr.Zero); Assert(pad.Position==0,"Backspace");
                foreach(char c in TypingPad.Passage) SendMessage(h,0x102,(IntPtr)c,IntPtr.Zero);
                Assert(pad.Position==TypingPad.Passage.Length,"Entire accented passage accepted");
                Console.WriteLine("Passage: "+TypingPad.Passage.Split(' ').Length+" words, "+TypingPad.Passage.Length+" characters");
            }
            using (var form=new Dashboard(delegate { return 0; })) using(var challenge=new Challenge()) { Assert(form.Controls.Count>0 && challenge.Controls.Count>0,"Both forms initialize"); }
        }
    }
}
