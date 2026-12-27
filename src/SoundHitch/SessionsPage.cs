using System.Windows.Forms.Automation;

namespace SoundHitch;

internal sealed class SessionsPage : TabPage
{
    private SessionRow[] displayed = [];
    private readonly Label summary = new()
    {
        AutoSize = true,
        Text = "Reading audio sessions…",
        LiveSetting = AutomationLiveSetting.Polite,
        Margin = new Padding(3, 4, 3, 12)
    };
    private readonly Label empty = new() { AutoSize = true, Visible = false };
    private readonly DataGridView grid = new()
    {
        AccessibleName = "Active audio sessions",
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        BackgroundColor = SystemColors.Window,
        GridColor = SystemColors.ControlLight,
        BorderStyle = BorderStyle.None,
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True, Padding = new Padding(3, 4, 3, 4) }
    };

    internal SessionsPage(Font headingFont) : base("Sessions")
    {
        UseVisualStyleBackColor = true;
        summary.Font = headingFont;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(summary, 0, 0);
        layout.Controls.Add(empty, 0, 1);
        layout.Controls.Add(grid, 0, 2);
        Controls.Add(layout);

        AddColumn("Application", 115);
        AddColumn("Display", 78);
        grid.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        AddColumn("Configured output", 168);
        AddColumn("Actual output", 168);
        AddColumn("Status", 134);
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(0, 1, 0, 1);
    }

    internal void ShowSnapshot(SessionSnapshot? snapshot, bool routing)
    {
        SessionRow[] rows = snapshot?.Rows().OrderBy(row => row.Application, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.ProcessId).ThenBy(row => row.ActualOutput).ToArray() ?? [];
        string state = routing ? "Routing active" : "Routing paused";
        string message = snapshot is null ? "Could not read audio sessions" : rows.Length switch
        {
            0 => "No active sessions",
            1 => $"1 active session · {state}",
            _ => $"{rows.Length} active sessions · {state}"
        };
        if (summary.Text != message)
        {
            summary.Text = message;
            empty.Text = snapshot is null ? "Retrying automatically…" : "Play audio in an app to see it here.";
            empty.Visible = rows.Length == 0;
            grid.Visible = rows.Length > 0;
        }

        // Leave the selection and scroll position alone when only the audio level changes.
        if (rows.SequenceEqual(displayed))
        {
            return;
        }

        while (grid.Rows.Count > rows.Length)
        {
            grid.Rows.RemoveAt(grid.Rows.Count - 1);
        }
        for (int i = 0; i < rows.Length; i++)
        {
            SessionRow row = rows[i];
            if (i < displayed.Length && row == displayed[i])
            {
                continue;
            }
            string rule = row.Rule == "—" ? "" : $"\n({row.Rule})";
            object[] cells = [$"{row.Application}\nPID {row.ProcessId}", row.Display,
                row.ConfiguredOutput, row.ActualOutput, row.Status + rule];
            if (i == grid.Rows.Count)
            {
                grid.Rows.Add(cells);
            }
            else
            {
                grid.Rows[i].SetValues(cells);
            }
        }
        if (!grid.Focused)
        {
            grid.ClearSelection();
        }
        displayed = rows;
    }

    private void AddColumn(string header, int width)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            MinimumWidth = width,
            FillWeight = width,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
    }
}
