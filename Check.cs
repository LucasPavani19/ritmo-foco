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
                    Assert(rows.Any(row => row.Controls.OfType<Button>().Any(button => button.Text == "TikTok")),
                        form.Text + ": suggestions visible");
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
            string temp = Path.GetTempFileName();
            string id = Guid.NewGuid().ToString("N");
            var domains = GuidedTrial.Domains;
            try {
                using (var preview = new TrialPreview()) {
                    preview.Opacity = 0; preview.Show(); preview.Size = preview.MinimumSize; preview.PerformLayout();
                    var grid = (TableLayoutPanel)preview.Controls[0];
                    var list = grid.Controls.OfType<ListBox>().Single();
                    Assert(list.Items.Cast<string>().SequenceEqual(domains) && list.ClientRectangle.Height >= list.ItemHeight * domains.Length,
                        "Preview shows every domain the test will affect");
                    foreach (var button in grid.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>())
                        Assert(button.Parent.ClientRectangle.Contains(button.Bounds),"Preview button fits at minimum size: " + button.Text);
                }
                using (var floating = new FloatingClock()) {
                    floating.Opacity = 0; floating.Show();
                    floating.UpdateDisplay("00:01:00","Teste guiado");
                    var clock = ((TableLayoutPanel)floating.Controls[0]).Controls.OfType<Label>().First();
                    Assert(floating.TopMost && !floating.ShowInTaskbar && clock.Text == "00:01:00","Floating timer shows remaining time above other windows");
                }
                GuidedTrial.SaveReceipt(temp,id);
                Assert(GuidedTrial.ReadReceipt(temp) == id,"Reopening the app can resume a pending verification");
                GuidedTrial.ClearReceipt(temp,id);
                Assert(!File.Exists(temp),"Completed verification removes its receipt");
                File.WriteAllText(temp,":: www.example.org # RitmoFoco-v1 " + id + "\r\n");
                Assert(GuidedTrial.VerifyRelease(temp,id,delegate { throw new Exception("HTTPS ran while a rule remained"); }) == ReleaseCheck.BlockRemaining,
                    "Remaining hosts rule prevents the verified state");
                File.WriteAllText(temp,"127.0.0.1 localhost\r\n");
                Assert(GuidedTrial.VerifyRelease(temp,id,name => name == domains[0]) == ReleaseCheck.AccessUnconfirmed,
                    "Removal alone does not confirm access");
                int requests = 0;
                Assert(GuidedTrial.VerifyRelease(temp,id,delegate { requests++; return true; }) == ReleaseCheck.Confirmed && requests == domains.Length,
                    "Verification requires HTTPS success for each demo address");
            } finally { File.Delete(temp); }
        }
        [STAThread] static void Main(string[] args) {
            if (args.Length == 1 && args[0] == "--https-guiado") {
                Assert(GuidedTrial.VerifyRelease(Session.HostsPath,null,GuidedTrial.CheckHttps) == ReleaseCheck.Confirmed,"Real Windows verification reached both HTTPS endpoints");
                return;
            }
            CheckConnection();
            CheckSessionLayout();
            CheckActionRows();
            CheckChallengeSpace();
            CheckPrivilegedRelease();
            CheckGuidedTrial();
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
