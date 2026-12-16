using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RitmoFoco {
    internal sealed class FocusEntry {
        public DateTime CompletedUtc;
        public int Minutes;
        public bool Pomodoro;
        public string Profile;
    }

    internal sealed class FocusSummary {
        public int TodayMinutes;
        public int WeekMinutes;
        public int TotalMinutes;
        public int TotalSessions;
        public int PomodoroBlocks;
        public int StreakDays;
        public int[] DailyMinutes;
        public string[] DailyLabels;
        public FocusEntry[] Recent;

        public static string FormatMinutes(int minutes) {
            if (minutes <= 0) return "0 min";
            if (minutes < 60) return minutes + " min";
            int hours = minutes / 60;
            int rest = minutes % 60;
            return rest == 0 ? hours + "h" : hours + "h " + rest + "min";
        }
    }

    internal sealed class FocusStatsStore {
        const int MaxEntries = 2000;
        readonly string path;

        public FocusStatsStore(string path) {
            this.path = path;
        }

        public FocusEntry[] Load() {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new FocusEntry[0];
            try {
                var root = XDocument.Load(path).Root;
                if (root == null || root.Name != "stats") return new FocusEntry[0];
                var entries = new List<FocusEntry>();
                foreach (var node in root.Elements("entry")) {
                    long ticks;
                    int mins;
                    if (!long.TryParse((string)node.Attribute("at"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                    if (!int.TryParse((string)node.Attribute("minutes"), NumberStyles.Integer, CultureInfo.InvariantCulture, out mins) || mins <= 0 || mins > 1440) continue;
                    string profile = ((string)node.Attribute("profile") ?? "Sessão avulsa").Trim();
                    if (profile.Length == 0) profile = "Sessão avulsa";
                    if (profile.Length > 45) profile = profile.Substring(0, 45);
                    bool isPomodoro = string.Equals((string)node.Attribute("pomodoro"), "1", StringComparison.Ordinal);
                    entries.Add(new FocusEntry {
                        CompletedUtc = new DateTime(ticks, DateTimeKind.Utc),
                        Minutes = mins,
                        Pomodoro = isPomodoro,
                        Profile = profile
                    });
                }
                return entries.ToArray();
            } catch (Exception) {
                return new FocusEntry[0];
            }
        }

        public void Record(DateTime completedUtc, int minutes, bool pomodoro, string profile) {
            if (string.IsNullOrEmpty(path) || minutes <= 0) return;
            if (minutes > 1440) minutes = 1440;
            string cleanProfile = string.IsNullOrWhiteSpace(profile) ? "Sessão avulsa" : profile.Trim();
            if (cleanProfile.Length > 45) cleanProfile = cleanProfile.Substring(0, 45);
            try {
                string folder = Path.GetDirectoryName(path);
                Directory.CreateDirectory(folder);
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {
                    var entries = Load().ToList();
                    entries.Add(new FocusEntry {
                        CompletedUtc = completedUtc.Kind == DateTimeKind.Utc ? completedUtc : completedUtc.ToUniversalTime(),
                        Minutes = minutes,
                        Pomodoro = pomodoro,
                        Profile = cleanProfile
                    });
                    if (entries.Count > MaxEntries) {
                        entries = entries.Skip(entries.Count - MaxEntries).ToList();
                    }
                    var doc = new XDocument(new XElement("stats", entries.Select(item => new XElement("entry",
                        new XAttribute("at", item.CompletedUtc.Ticks.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("minutes", item.Minutes.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("pomodoro", item.Pomodoro ? "1" : "0"),
                        new XAttribute("profile", item.Profile)))));
                    string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                    try {
                        doc.Save(temp);
                        if (File.Exists(path)) File.Replace(temp, path, null);
                        else File.Move(temp, path);
                    } finally {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public FocusSummary Summarize(DateTime nowLocal) {
            var entries = Load();
            DateTime today = nowLocal.Date;
            DateTime weekStart = today.AddDays(-6);
            var daily = new int[7];
            var labels = new string[7];
            var culture = CultureInfo.GetCultureInfo("pt-BR");
            for (int i = 0; i < 7; i++) {
                DateTime day = weekStart.AddDays(i);
                if (i == 6) labels[i] = "Hoje";
                else labels[i] = culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek).TrimEnd('.');
            }

            int totalMinutes = 0;
            int totalSessions = 0;
            int pomodoroBlocks = 0;
            var activeDates = new HashSet<DateTime>();

            foreach (var entry in entries) {
                totalMinutes += entry.Minutes;
                totalSessions++;
                if (entry.Pomodoro) pomodoroBlocks++;
                DateTime localDate = entry.CompletedUtc.ToLocalTime().Date;
                activeDates.Add(localDate);
                int offset = (int)(localDate - weekStart).TotalDays;
                if (offset >= 0 && offset < 7) daily[offset] += entry.Minutes;
            }

            int streak = 0;
            DateTime cursor = activeDates.Contains(today) ? today : today.AddDays(-1);
            while (activeDates.Contains(cursor)) {
                streak++;
                cursor = cursor.AddDays(-1);
            }

            int weekTotal = 0;
            for (int i = 0; i < 7; i++) weekTotal += daily[i];

            return new FocusSummary {
                TodayMinutes = daily[6],
                WeekMinutes = weekTotal,
                TotalMinutes = totalMinutes,
                TotalSessions = totalSessions,
                PomodoroBlocks = pomodoroBlocks,
                StreakDays = streak,
                DailyMinutes = daily,
                DailyLabels = labels,
                Recent = entries.OrderByDescending(item => item.CompletedUtc).Take(12).ToArray()
            };
        }
    }

    internal sealed class StatsChart : Control {
        readonly int[] values;
        readonly string[] labels;

        public StatsChart(int[] values, string[] labels) {
            this.values = values ?? new int[7];
            this.labels = labels ?? new string[7];
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
            TabStop = false;
            BackColor = UI.Surface;
            ForeColor = UI.Ink;
            AccessibleName = "Minutos focados nos últimos 7 dias";
        }

        protected override void OnPaint(PaintEventArgs e) {
            var bounds = ClientRectangle;
            using (var bg = new SolidBrush(UI.Surface)) e.Graphics.FillRectangle(bg, bounds);
            ControlPaint.DrawBorder(e.Graphics, bounds, UI.Border, ButtonBorderStyle.Solid);
            if (bounds.Width < 140 || bounds.Height < 60) return;

            int count = Math.Min(values.Length, labels.Length);
            int max = 1;
            for (int i = 0; i < count; i++) {
                if (values[i] > max) max = values[i];
            }

            const int padX = 16;
            const int topPad = 24;
            const int bottomPad = 26;
            int chartWidth = bounds.Width - padX * 2;
            int chartHeight = Math.Max(16, bounds.Height - topPad - bottomPad);
            int slotWidth = chartWidth / count;
            int barWidth = Math.Max(14, Math.Min(36, slotWidth - 14));
            Color trackColor = SystemInformation.HighContrast ? SystemColors.ControlDark : Color.FromArgb(230, 239, 236);

            using (var barBrush = new SolidBrush(UI.Accent))
            using (var trackBrush = new SolidBrush(trackColor))
            using (var smallFont = new Font("Segoe UI", 8.5f)) {
                for (int i = 0; i < count; i++) {
                    int x = padX + i * slotWidth + (slotWidth - barWidth) / 2;
                    e.Graphics.FillRectangle(trackBrush, x, topPad, barWidth, chartHeight);
                    if (values[i] > 0) {
                        int h = Math.Max(4, (int)Math.Round(chartHeight * (values[i] / (double)max)));
                        int y = topPad + chartHeight - h;
                        e.Graphics.FillRectangle(barBrush, x, y, barWidth, h);
                        string valText = values[i] + "m";
                        var valRect = new Rectangle(padX + i * slotWidth, Math.Max(2, y - 18), slotWidth, 16);
                        TextRenderer.DrawText(e.Graphics, valText, smallFont, valRect, UI.Ink,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    var labelRect = new Rectangle(padX + i * slotWidth, topPad + chartHeight + 4, slotWidth, 18);
                    TextRenderer.DrawText(e.Graphics, labels[i], smallFont, labelRect, i == count - 1 ? UI.Ink : UI.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }
    }

    internal sealed class StatsDialog : Form {
        public StatsDialog(FocusStatsStore store) {
            UI.Window(this, "Estatísticas de foco", new Size(620, 540), new Size(560, 570));
            var grid = UI.Grid();
            Controls.Add(grid);
            UI.Add(grid, UI.Title("Estatísticas de foco"), 46);
            var subtitle = UI.Label("Resumo salvo apenas neste computador, sem conta nem telemetria.", 10);
            subtitle.ForeColor = UI.Muted;
            UI.Add(grid, subtitle, 28);

            var summary = (store ?? new FocusStatsStore(null)).Summarize(DateTime.Now);

            var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 6, 0, 8) };
            // Give the only row the space remaining after the outer margins.
            cards.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
            cards.Controls.Add(MetricCard("Hoje", FocusSummary.FormatMinutes(summary.TodayMinutes), false), 0, 0);
            cards.Controls.Add(MetricCard("Últimos 7 dias", FocusSummary.FormatMinutes(summary.WeekMinutes), false), 1, 0);
            cards.Controls.Add(MetricCard("Sequência", summary.StreakDays + (summary.StreakDays == 1 ? " dia" : " dias"), false), 2, 0);
            cards.Controls.Add(MetricCard("Total concluído", FocusSummary.FormatMinutes(summary.TotalMinutes), true), 3, 0);
            UI.Add(grid,cards,96);

            var chartLabel = UI.Label("Minutos nos últimos 7 dias · " + summary.TotalSessions +
                (summary.TotalSessions == 1 ? " sessão" : " sessões") + " (" + summary.PomodoroBlocks + " Pomodoro)", 10);
            chartLabel.Font = new Font("Segoe UI Semibold", 10);
            UI.Add(grid, chartLabel, 26);
            UI.Add(grid, new StatsChart(summary.DailyMinutes, summary.DailyLabels) { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 8) }, 126);

            var recentLabel = UI.Label("Sessões recentes", 10);
            recentLabel.Font = new Font("Segoe UI Semibold", 10);
            UI.Add(grid, recentLabel, 26);

            var history = new TextBox {
                Multiline = true,
                ReadOnly = true,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                AccessibleName = "Sessões recentes"
            };
            UI.Input(history);
            if (summary.Recent.Length == 0) {
                history.Text = "Nenhuma sessão concluída ainda. Conclua um foco ou bloco de Pomodoro para acompanhar seu ritmo.";
            } else {
                history.Lines = summary.Recent.Select(item =>
                    item.CompletedUtc.ToLocalTime().ToString("dd/MM HH:mm") + "  ·  " +
                    FocusSummary.FormatMinutes(item.Minutes) + "  ·  " +
                    (item.Pomodoro ? "Pomodoro" : "Avulso") + "  ·  " + item.Profile).ToArray();
            }
            UI.Add(grid, history, 0);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var close = UI.Button("Fechar", true);
            close.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(close);
            UI.AddActionRow(grid, actions);
            AcceptButton = CancelButton = close;
        }

        static Control MetricCard(string caption, string value, bool last) {
            var panel = new Panel {
                Dock = DockStyle.Fill,
                BackColor = UI.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(8, 6, 8, 6),
                Margin = last ? Padding.Empty : new Padding(0, 0, 8, 0)
            };
            var content = new TableLayoutPanel {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var title = new Label {
                Text = caption,
                AutoSize = true,
                Font = new Font("Segoe UI",9),
                ForeColor = UI.Muted,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft
            };
            var number = new Label {
                Text = value,
                Font = new Font("Segoe UI Semibold",13),
                ForeColor = UI.Ink,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft
            };
            content.Controls.Add(title,0,0);
            content.Controls.Add(number,0,1);
            panel.Controls.Add(content);
            return panel;
        }
    }
}
