// Target resolution: common sizes or a custom value

using System;
using System.Drawing;
using System.Windows.Forms;

namespace VrcResizer
{
    class SizePicker : FlowLayoutPanel
    {
        // Length of the short side
        static readonly int[] Presets = { 480, 720, 1080, 1440, 2160 };
        static readonly string[] Names =
        {
            "480p  (854×480)", "720p  (1280×720, HD)", "1080p  (1920×1080, Full HD)", "1440p  (2560×1440, QHD)", "2160p  (3840×2160, 4K)"
        };

        readonly ComboBox combo;
        readonly NumericUpDown custom;
        readonly Label unit;

        public event EventHandler ValueChanged;

        public SizePicker()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
            Margin = new Padding(0);

            combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, Anchor = AnchorStyles.Left };
            combo.Items.AddRange(Names);
            combo.Items.Add(L.T("Custom…"));
            custom = new NumericUpDown { Minimum = 100, Maximum = 8640, Increment = 10, Width = 70, Anchor = AnchorStyles.Left, Visible = false };
            unit = new Label { Text = L.T("pixels (short side)"), AutoSize = true, Anchor = AnchorStyles.Left, Visible = false };
            Controls.AddRange(new Control[] { combo, custom, unit });

            combo.SelectedIndexChanged += (s, e) =>
            {
                bool own = combo.SelectedIndex == Presets.Length;
                custom.Visible = unit.Visible = own;
                if (!own) custom.Value = Presets[combo.SelectedIndex]; // starting value in case "Custom" is picked next
                Raise();
            };
            custom.ValueChanged += (s, e) => { if (combo.SelectedIndex == Presets.Length) Raise(); };
            Value = 1080;
        }

        void Raise() { if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); }

        public int Value
        {
            get { return combo.SelectedIndex < Presets.Length ? Presets[combo.SelectedIndex] : (int)custom.Value; }
            set
            {
                int i = Array.IndexOf(Presets, value);
                custom.Value = Math.Max(custom.Minimum, Math.Min(custom.Maximum, value));
                combo.SelectedIndex = i >= 0 ? i : Presets.Length;
            }
        }
    }
}
