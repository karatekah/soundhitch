using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SoundHitch;

internal sealed class OverviewGrid : DataGridView
{
    private readonly Dictionary<string, (string Name, Bitmap? Icon)> identities = new(StringComparer.OrdinalIgnoreCase);
    private readonly Bitmap fallback = SystemIcons.Application.ToBitmap();
    private readonly Font emphasis;
    private OverviewRow[] displayed = [];
    private bool compact;
    internal event Action<string, Point>? RouteRequested;

    internal OverviewGrid()
    {
        AccessibleName = "Audio routing by application";
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        DoubleBuffered = true;
        ReadOnly = true;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = false;
        RowHeadersVisible = MultiSelect = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        BackgroundColor = SystemColors.Window;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        GridColor = SystemColors.ControlLight;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        EnableHeadersVisualStyles = false;
        ColumnHeadersDefaultCellStyle.BackColor = SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(239, 244, 250);
        ColumnHeadersDefaultCellStyle.ForeColor = SystemInformation.HighContrast ? SystemColors.ControlText : Color.FromArgb(54, 72, 94);
        ColumnHeadersDefaultCellStyle.SelectionBackColor = ColumnHeadersDefaultCellStyle.BackColor;
        ColumnHeadersDefaultCellStyle.SelectionForeColor = ColumnHeadersDefaultCellStyle.ForeColor;
        DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        emphasis = new Font(Font, FontStyle.Bold);
        AddColumn("Application", 26);
        AddColumn("Display", 14);
        AddColumn("Current output", 35);
        AddColumn("Status", 25);
        Columns.Add(new DataGridViewButtonColumn
        {
            HeaderText = "Route",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle { Padding = new Padding(3, 6, 3, 6) }
        });
        CellContentClick += (_, e) =>
        {
            if (e.ColumnIndex == 4 && e.RowIndex >= 0) OpenRoute(e.RowIndex);
        };
        Columns[0].DefaultCellStyle.Font = emphasis;
        Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        Columns[1].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        UpdateMetrics();
        DpiChangedAfterParent += (_, _) => UpdateMetrics();
        ClientSizeChanged += (_, _) => FitColumns();
        CellPainting += PaintIndicator;
    }

    private void OpenRoute(int index)
    {
        if (Rows[index].Tag is not OverviewRow { Path: { } path }) return;
        var bounds = GetCellDisplayRectangle(4, index, true);
        RouteRequested?.Invoke(path, PointToScreen(new Point(bounds.Right, bounds.Bottom)));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && CurrentRow is { } row)
        {
            OpenRoute(row.Index);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void AddColumn(string title, int weight) => Columns.Add(new DataGridViewTextBoxColumn
    {
        HeaderText = title,
        FillWeight = weight,
        SortMode = DataGridViewColumnSortMode.NotSortable
    });

    private void UpdateMetrics()
    {
        ColumnHeadersDefaultCellStyle.Padding = new Padding(LogicalToDeviceUnits(7));
        DefaultCellStyle.Padding = new Padding(LogicalToDeviceUnits(8));
        RowTemplate.MinimumHeight = LogicalToDeviceUnits(48);
        Columns[4].Width = LogicalToDeviceUnits(72);
        foreach (DataGridViewRow row in Rows)
        {
            row.MinimumHeight = RowTemplate.MinimumHeight;
        }
        FitColumns(force: true);
    }

    // Keep the display number beside the app when a separate column won't fit.
    private void FitColumns(bool force = false)
    {
        bool wide = ClientSize.Width >= LogicalToDeviceUnits(622);
        bool narrow = ClientSize.Width < LogicalToDeviceUnits(477);
        if (!force && Columns[1].Visible == wide && compact == narrow)
        {
            return;
        }
        compact = narrow;
        Columns[1].Visible = wide;
        Columns[0].FillWeight = compact ? 35 : 26;
        Columns[0].DefaultCellStyle.Padding = new Padding(LogicalToDeviceUnits(compact ? 30 : 46), 8, 3, 8);
        Columns[3].DefaultCellStyle.Padding = new Padding(LogicalToDeviceUnits(compact ? 15 : 24), 8, 3, 8);
        for (int i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].Tag is OverviewRow app)
            {
                Rows[i].Cells[0].Value = AppLabel(app);
            }
        }
    }

    private string AppLabel(OverviewRow app)
    {
        string name = Identity(app).Name;
        if (Columns[1].Visible || app.Display == "—")
        {
            return name;
        }
        return app.Display.Contains(',') ? $"{name}\nDisplays {app.Display}" : $"{name}\nDisplay {app.Display}";
    }

    internal void ShowApps(OverviewRow[] apps)
    {
        Array.Sort(apps, (a, b) =>
        {
            int order = StringComparer.CurrentCultureIgnoreCase.Compare(Identity(a).Name, Identity(b).Name);
            return order != 0 ? order : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
        });
        if (apps.SequenceEqual(displayed))
        {
            return;
        }

        var selected = CurrentRow?.Tag as OverviewRow;
        Visible = apps.Length > 0;
        RowCount = apps.Length;
        for (int i = 0; i < apps.Length; i++)
        {
            var app = apps[i];
            if (i < displayed.Length && displayed[i] == app)
            {
                continue;
            }
            var row = Rows[i];
            row.Tag = app;
            row.Cells[4] = app.Path is null ? new DataGridViewTextBoxCell() : new DataGridViewButtonCell();
            row.SetValues(AppLabel(app), app.Display, app.Output, app.Status, app.Path is null ? "—" : "Route…");
            row.Cells[4].ToolTipText = app.Path is null ? "Application path unavailable" : $"Route {Identity(app).Name} (Enter)";
            row.Cells[0].ToolTipText = app.Path ?? app.Application;
            row.Cells[0].Tag = Identity(app).Icon;
            row.Cells[3].Style.ForeColor = StatusColor(app.Indicator);
        }
        displayed = apps;
        if (Focused && selected is not null)
        {
            int index = Array.FindIndex(apps, app => app.Path == selected.Path && app.Application == selected.Application);
            if (index >= 0 && CurrentCell is { } current && index != current.RowIndex)
            {
                CurrentCell = Rows[index].Cells[current.ColumnIndex];
            }
        }
        else if (!Focused)
        {
            ClearSelection();
        }

        foreach (var (path, identity) in identities)
        {
            if (!apps.Any(app => string.Equals(app.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                identities.Remove(path);
                identity.Icon?.Dispose();
            }
        }
    }

    private (string Name, Bitmap? Icon) Identity(OverviewRow app)
    {
        if (app.Path is not { } path || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return (app.Application, null);
        }
        if (!identities.TryGetValue(path, out var identity))
        {
            try
            {
                string? name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                using var icon = Icon.ExtractAssociatedIcon(path);
                identity = (string.IsNullOrEmpty(name) ? app.Application : name, icon?.ToBitmap());
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
            {
                identity = (app.Application, null);
            }
            identities.Add(path, identity);
        }
        return identity;
    }

    private static Color StatusColor(RouteIndicator indicator) => SystemInformation.HighContrast
        ? SystemColors.WindowText : indicator switch
        {
            RouteIndicator.Match => Color.FromArgb(0, 110, 72),
            RouteIndicator.Fixed => Color.FromArgb(24, 83, 178),
            RouteIndicator.Followed => Color.FromArgb(107, 62, 163),
            RouteIndicator.Attention => Color.FromArgb(151, 77, 0),
            _ => Color.FromArgb(77, 94, 115)
        };

    private void PaintIndicator(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex is not (0 or 3) || e.Graphics is not { } graphics)
        {
            return;
        }
        e.Paint(e.ClipBounds, e.PaintParts);
        e.Handled = true;
        int iconSize = compact ? 20 : 28;
        int dotSize = compact ? 6 : 8;
        int size = LogicalToDeviceUnits(e.ColumnIndex == 0 ? iconSize : dotSize);
        var area = new Rectangle(e.CellBounds.X + LogicalToDeviceUnits(compact ? 5 : 9),
            e.CellBounds.Y + (e.CellBounds.Height - size) / 2, size, size);
        var state = graphics.Save();
        graphics.SetClip(e.CellBounds, CombineMode.Intersect);
        if (e.ColumnIndex == 0)
        {
            graphics.DrawImage(Rows[e.RowIndex].Cells[0].Tag as Bitmap ?? fallback, area);
        }
        else
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var style = e.CellStyle!;
            using var brush = new SolidBrush((e.State & DataGridViewElementStates.Selected) != 0
                ? style.SelectionForeColor : style.ForeColor);
            graphics.FillEllipse(brush, area);
        }
        graphics.Restore(state);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var identity in identities.Values)
            {
                identity.Icon?.Dispose();
            }
            identities.Clear();
            fallback.Dispose();
            emphasis.Dispose();
        }
        base.Dispose(disposing);
    }
}
