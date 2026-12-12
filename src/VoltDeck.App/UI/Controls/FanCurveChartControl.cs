using System.Drawing;
using System.Drawing.Drawing2D;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.UI.Controls;

/// <summary>
/// Interactive G-Helper-inspired fan curve editor chart rendered with crisp anti-aliased GDI+.
/// Supports dragging control points with monotonic and high-temperature safety enforcement,
/// plus a live vertical temperature indicator crosshair.
/// </summary>
internal sealed class FanCurveChartControl : Control
{
    private const int MinTempC = 30;
    private const int MaxTempC = 100;
    private const int PadLeft = 48;
    private const int PadRight = 22;
    private const int PadTop = 22;
    private const int PadBottom = 34;
    private const int NodeHitRadius = 12;

    private List<FanCurvePoint> _points = FanCurveSettings.CreateBalancedCpuCurve();
    private Color _accentColor = Theme.AccentCyan;
    private bool _isGpuCurve;
    private bool _readOnly;
    private double? _liveTempC;
    private int _hoveredIndex = -1;
    private int _draggingIndex = -1;

    public FanCurveChartControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        BackColor = Theme.BgWindow;
        ForeColor = Theme.TextPrimary;
        Height = 248;
        MinimumSize = new Size(220, 140);
        Cursor = Cursors.Default;
    }

    public event EventHandler? CurveChanged;

    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            _readOnly = value;
            if (value)
            {
                _hoveredIndex = -1;
                _draggingIndex = -1;
                Cursor = Cursors.Default;
            }
            Invalidate();
        }
    }

    public bool IsGpuCurve
    {
        get => _isGpuCurve;
        set
        {
            _isGpuCurve = value;
            _accentColor = value ? Theme.AccentEmerald : Theme.AccentCyan;
            Invalidate();
        }
    }

    public double? LiveTemperatureC
    {
        get => _liveTempC;
        set
        {
            if (_liveTempC != value)
            {
                _liveTempC = value;
                Invalidate();
            }
        }
    }

    public void SetCurve(IReadOnlyList<FanCurvePoint> points, bool isGpu)
    {
        _isGpuCurve = isGpu;
        _accentColor = isGpu ? Theme.AccentEmerald : Theme.AccentCyan;
        _points = FanCurvePolicy.SanitizeCurve(points, isGpu);
        _hoveredIndex = -1;
        _draggingIndex = -1;
        Invalidate();
    }

    public List<FanCurvePoint> GetCurve() => _points.Select(p => p.Clone()).ToList();

    private RectangleF GetPlotRect()
    {
        float w = Math.Max(80, Width - PadLeft - PadRight);
        float h = Math.Max(60, Height - PadTop - PadBottom);
        return new RectangleF(PadLeft, PadTop, w, h);
    }

    private PointF DataToScreen(double tempC, double dutyPct, RectangleF plot)
    {
        float xNorm = (float)((Math.Clamp(tempC, MinTempC, MaxTempC) - MinTempC) / (MaxTempC - MinTempC));
        float yNorm = (float)(Math.Clamp(dutyPct, 0, 100) / 100.0);
        return new PointF(
            plot.Left + xNorm * plot.Width,
            plot.Bottom - yNorm * plot.Height);
    }

    private (int TempC, int DutyPct) ScreenToData(Point pt, RectangleF plot)
    {
        double xNorm = Math.Clamp((pt.X - plot.Left) / plot.Width, 0, 1);
        double yNorm = Math.Clamp((plot.Bottom - pt.Y) / plot.Height, 0, 1);
        int temp = (int)Math.Round(MinTempC + xNorm * (MaxTempC - MinTempC));
        int duty = (int)Math.Round(yNorm * 100.0);
        return (temp, duty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_readOnly || e.Button != MouseButtons.Left) return;

        var idx = FindHitNode(e.Location);
        if (idx >= 0)
        {
            _draggingIndex = idx;
            Capture = true;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_readOnly) return;
        if (_draggingIndex >= 0 && _draggingIndex < _points.Count)
        {
            var plot = GetPlotRect();
            var (temp, duty) = ScreenToData(e.Location, plot);

            int minAllowedTemp = _draggingIndex == 0 ? 35 : _points[_draggingIndex - 1].TemperatureC + 3;
            int maxAllowedTemp = _draggingIndex == _points.Count - 1 ? 98 : _points[_draggingIndex + 1].TemperatureC - 3;
            temp = Math.Clamp(temp, Math.Min(minAllowedTemp, maxAllowedTemp), Math.Max(minAllowedTemp, maxAllowedTemp));

            // Enforce safety floor at extreme temps
            double highFloorTemp = _isGpuCurve ? FanCurvePolicy.GpuHighTempFloorC : FanCurvePolicy.CpuHighTempFloorC;
            double critTemp = _isGpuCurve ? FanCurvePolicy.GpuCriticalTempC : FanCurvePolicy.CpuCriticalTempC;
            if (temp >= critTemp) duty = 100;
            else if (temp >= highFloorTemp) duty = Math.Max(duty, 85);

            _points[_draggingIndex].TemperatureC = temp;
            _points[_draggingIndex].FanSpeedPercent = Math.Clamp(duty, 0, 100);

            // Keep curve monotonic while dragging
            for (int i = _draggingIndex + 1; i < _points.Count; i++)
            {
                if (_points[i].FanSpeedPercent < _points[i - 1].FanSpeedPercent)
                    _points[i].FanSpeedPercent = _points[i - 1].FanSpeedPercent;
            }
            for (int i = _draggingIndex - 1; i >= 0; i--)
            {
                if (_points[i].FanSpeedPercent > _points[i + 1].FanSpeedPercent)
                    _points[i].FanSpeedPercent = _points[i + 1].FanSpeedPercent;
            }

            Invalidate();
            CurveChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        int hit = FindHitNode(e.Location);
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_draggingIndex >= 0)
        {
            _draggingIndex = -1;
            Capture = false;
            _points = FanCurvePolicy.SanitizeCurve(_points, _isGpuCurve);
            Invalidate();
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_draggingIndex < 0 && _hoveredIndex >= 0)
        {
            _hoveredIndex = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    private int FindHitNode(Point mouse)
    {
        var plot = GetPlotRect();
        int best = -1;
        float bestDistSq = NodeHitRadius * NodeHitRadius;
        for (int i = 0; i < _points.Count; i++)
        {
            var pt = DataToScreen(_points[i].TemperatureC, _points[i].FanSpeedPercent, plot);
            float dx = mouse.X - pt.X;
            float dy = mouse.Y - pt.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 <= bestDistSq)
            {
                bestDistSq = d2;
                best = i;
            }
        }
        return best;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var plot = GetPlotRect();

        // Outer frame
        using (var bgBrush = new SolidBrush(Theme.BgWindow))
            g.FillRectangle(bgBrush, ClientRectangle);

        using (var borderPen = new Pen(Theme.Border, 1f))
            g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);

        // High-temperature safety floor band
        double floorTemp = _isGpuCurve ? FanCurvePolicy.GpuHighTempFloorC : FanCurvePolicy.CpuHighTempFloorC;
        var floorTopLeft = DataToScreen(floorTemp, 100, plot);
        var dangerRect = new RectangleF(floorTopLeft.X, plot.Top, Math.Max(0, plot.Right - floorTopLeft.X), plot.Height);
        if (dangerRect.Width > 2)
        {
            using var dangerBrush = new SolidBrush(Color.FromArgb(26, Theme.AccentRose));
            g.FillRectangle(dangerBrush, dangerRect);

            using var dangerTextBrush = new SolidBrush(Color.FromArgb(170, Theme.AccentRose));
            g.DrawString("Safety", Theme.FontSmall, dangerTextBrush, dangerRect.Left + 4, plot.Top + 4);
        }

        // Gridlines & axis labels
        using (var gridPen = new Pen(Theme.Divider, 1f))
        using (var axisBrush = new SolidBrush(Theme.TextMuted))
        {
            for (int duty = 0; duty <= 100; duty += 25)
            {
                var p = DataToScreen(MinTempC, duty, plot);
                g.DrawLine(gridPen, plot.Left, p.Y, plot.Right, p.Y);
                var lbl = $"{duty}%";
                var sz = g.MeasureString(lbl, Theme.FontSmall);
                g.DrawString(lbl, Theme.FontSmall, axisBrush, plot.Left - sz.Width - 6, p.Y - sz.Height / 2f);
            }

            for (int temp = 30; temp <= 100; temp += 10)
            {
                var p = DataToScreen(temp, 0, plot);
                g.DrawLine(gridPen, p.X, plot.Top, p.X, plot.Bottom);
                var lbl = $"{temp}°C";
                var sz = g.MeasureString(lbl, Theme.FontSmall);
                g.DrawString(lbl, Theme.FontSmall, axisBrush, p.X - sz.Width / 2f, plot.Bottom + 6);
            }
        }

        // Plot border
        using (var axisPen = new Pen(Theme.Border, 1f))
            g.DrawRectangle(axisPen, plot.Left, plot.Top, plot.Width, plot.Height);

        if (_points.Count < 2) return;

        // Build full curve path extending cleanly from MinTempC to MaxTempC
        var screenPts = new List<PointF>(_points.Count + 2)
        {
            DataToScreen(MinTempC, _points[0].FanSpeedPercent, plot)
        };
        foreach (var pt in _points)
            screenPts.Add(DataToScreen(pt.TemperatureC, pt.FanSpeedPercent, plot));
        screenPts.Add(DataToScreen(MaxTempC, _points[^1].FanSpeedPercent, plot));

        // Translucent gradient area fill under curve
        var areaPts = new List<PointF>(screenPts.Count + 2)
        {
            new(plot.Left, plot.Bottom)
        };
        areaPts.AddRange(screenPts);
        areaPts.Add(new PointF(plot.Right, plot.Bottom));

        using (var fillBrush = new LinearGradientBrush(
            new PointF(0, plot.Top),
            new PointF(0, plot.Bottom),
            Color.FromArgb(72, _accentColor),
            Color.FromArgb(6, _accentColor)))
        {
            g.FillPolygon(fillBrush, areaPts.ToArray());
        }

        // Curve line
        using (var curvePen = new Pen(_accentColor, 2.5f) { LineJoin = LineJoin.Round })
        {
            g.DrawLines(curvePen, screenPts.ToArray());
        }

        // Live temperature crosshair & target dot
        if (_liveTempC.HasValue && _liveTempC.Value >= MinTempC && _liveTempC.Value <= MaxTempC)
        {
            int liveDuty = FanCurvePolicy.InterpolateCurve(_liveTempC.Value, _points);
            var liveScreen = DataToScreen(_liveTempC.Value, liveDuty, plot);

            using (var dashPen = new Pen(Theme.AccentAmber, 1.5f) { DashStyle = DashStyle.Dash })
                g.DrawLine(dashPen, liveScreen.X, plot.Top, liveScreen.X, plot.Bottom);

            using (var dotBrush = new SolidBrush(Theme.AccentAmber))
                g.FillEllipse(dotBrush, liveScreen.X - 5, liveScreen.Y - 5, 10, 10);

            var badge = $"Live {_liveTempC.Value:0}°C → {liveDuty}%";
            var bSz = g.MeasureString(badge, Theme.FontSmall);
            float bx = Math.Clamp(liveScreen.X - bSz.Width / 2f, plot.Left + 4, plot.Right - bSz.Width - 6);
            float by = Math.Max(plot.Top + 4, liveScreen.Y - bSz.Height - 12);
            var bRect = new RectangleF(bx - 4, by - 2, bSz.Width + 8, bSz.Height + 4);
            using (var bg = new SolidBrush(Theme.BgCard))
            using (var pen = new Pen(Theme.AccentAmber, 1f))
            using (var txt = new SolidBrush(Theme.AccentAmber))
            {
                g.FillRectangle(bg, bRect);
                g.DrawRectangle(pen, bRect.X, bRect.Y, bRect.Width, bRect.Height);
                g.DrawString(badge, Theme.FontSmall, txt, bx, by);
            }
        }

        // Control point handles
        for (int i = 0; i < _points.Count; i++)
        {
            var pt = DataToScreen(_points[i].TemperatureC, _points[i].FanSpeedPercent, plot);
            bool active = i == _draggingIndex || i == _hoveredIndex;
            float r = active ? 7.5f : 5.5f;

            using (var fill = new SolidBrush(active ? Theme.TextPrimary : Theme.BgCard))
            using (var ring = new Pen(_accentColor, active ? 3f : 2.2f))
            {
                g.FillEllipse(fill, pt.X - r, pt.Y - r, r * 2, r * 2);
                g.DrawEllipse(ring, pt.X - r, pt.Y - r, r * 2, r * 2);
            }

            if (active)
            {
                var tip = $"{_points[i].TemperatureC}°C / {_points[i].FanSpeedPercent}%";
                var sz = g.MeasureString(tip, Theme.FontSmall);
                float tx = Math.Clamp(pt.X - sz.Width / 2f, plot.Left + 2, plot.Right - sz.Width - 4);
                float ty = pt.Y > plot.Top + 28 ? pt.Y - sz.Height - 12 : pt.Y + 12;
                using var bg = new SolidBrush(Theme.BgControl);
                using var border = new Pen(_accentColor, 1f);
                using var txt = new SolidBrush(Theme.TextPrimary);
                g.FillRectangle(bg, tx - 4, ty - 2, sz.Width + 8, sz.Height + 4);
                g.DrawRectangle(border, tx - 4, ty - 2, sz.Width + 8, sz.Height + 4);
                g.DrawString(tip, Theme.FontSmall, txt, tx, ty);
            }
        }
    }
}
