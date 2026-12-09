using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SetupCraft.Studio.Ui
{
    /// <summary>
    /// 数值输入框：TextBox + ▲▼ 步进按钮 + 滚轮 + 非法输入回滚 + Min/Max 钳制。
    /// 关键防坑：TextBox.TextChanged 是延迟事件，程序化赋值时置 suppress 布尔无效——
    /// 用 _lastSet 值相等守卫避免重建死循环（与 PropertyPanel 同款）。
    /// </summary>
    public sealed class NumberBox : UserControl
    {
        private readonly TextBox _tb;
        private readonly double _min, _max, _step;
        private string _lastSet;
        private bool _updating;

        public event EventHandler<NumberBoxValueEventArgs> ValueChanged;

        public double Value { get; private set; }

        /// <summary>
        /// 显式允许滚轮步进（默认 false＝按键盘焦点判断）。宿主可在设计器内强制启用；
        /// 也作为 headless 测试的确定性焦点替身，避免依赖窗口激活状态。
        /// </summary>
        public bool WheelEnabled { get; set; }

        public NumberBox(double value, double min, double max, double step)
        {
            _min = min; _max = max; _step = step > 0 ? step : 1;
            Value = Clamp(value);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });

            _tb = StudioUi.Input(Format(Value));
            _lastSet = _tb.Text;
            _tb.TextChanged += OnTextChanged;
            _tb.PreviewMouseWheel += OnWheel;
            Grid.SetColumn(_tb, 0);
            g.Children.Add(_tb);

            StackPanel sp = new StackPanel { Width = 18 };
            RepeatButton up = StepButton("▲", 1);
            RepeatButton down = StepButton("▼", -1);
            sp.Children.Add(up);
            sp.Children.Add(down);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            Content = g;
            ToolTip = "点击输入框后可用滚轮步进；未聚焦时滚轮交给属性列表滚动，避免误改数值";
        }

        private RepeatButton StepButton(string glyph, int dir)
        {
            RepeatButton b = new RepeatButton
            {
                Content = glyph,
                Height = 12,
                FontSize = 8,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = StudioUi.B(StudioUi.Muted),
                Delay = 300,
                Interval = 60,
                ToolTip = dir > 0 ? "增加" : "减少"
            };
            b.Click += delegate(object s, RoutedEventArgs e) { Commit(Value + _step * dir); };
            return b;
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            // U19：滚动属性列表时鼠标常会滑过数字框；若此时仍吃滚轮改值，
            // 会误改属性并触发画布重建/选中态抖动。只有该数字框已获得键盘焦点才响应滚轮。
            if (!WheelEnabled && !IsKeyboardFocusWithin && !_tb.IsKeyboardFocusWithin) return;
            double dir = e.Delta > 0 ? 1 : -1;
            double mult = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : ((Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 0.1 : 1);
            Commit(Value + _step * dir * mult);
            e.Handled = true;
        }

        private void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_updating) return;
            string text = _tb.Text;
            if (string.Equals(_lastSet, text, StringComparison.Ordinal)) return; // 值相等守卫
            double v;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                // 非法输入：不提交，但也不立刻回滚（允许用户输入 "-"/"." 等中间态）
                return;
            }
            Commit(v);
        }

        private void Commit(double v)
        {
            double clamped = Clamp(v);
            Value = clamped;
            string formatted = Format(clamped);
            _lastSet = formatted;
            _updating = true;
            if (!string.Equals(_tb.Text, formatted, StringComparison.Ordinal)) _tb.Text = formatted;
            _updating = false;
            _tb.Select(_tb.Text.Length, 0);
            if (ValueChanged != null) ValueChanged(this, new NumberBoxValueEventArgs(clamped));
        }

        /// <summary>程序化设值（不触发 ValueChanged，常用于属性面板重建）。</summary>
        public void SetValueSilently(double v)
        {
            Value = Clamp(v);
            string formatted = Format(Value);
            _lastSet = formatted;
            _updating = true;
            if (!string.Equals(_tb.Text, formatted, StringComparison.Ordinal)) _tb.Text = formatted;
            _updating = false;
        }

        private double Clamp(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return _min;
            return v < _min ? _min : (v > _max ? _max : v);
        }

        private static string Format(double v)
        {
            return Math.Abs(v - Math.Round(v)) < 0.0001
                ? Math.Round(v).ToString(CultureInfo.InvariantCulture)
                : v.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    public sealed class NumberBoxValueEventArgs : EventArgs
    {
        public double Value { get; private set; }
        public NumberBoxValueEventArgs(double value) { Value = value; }
    }
}
