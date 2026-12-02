using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.DesignSystem;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class TouchNavigationHost
{
    internal static void CheckOwnedInput(string output)
    {
        var foreground = WindowEventListener.ForegroundWindow;
        using var host = new TouchNavigationHost();
        var inputs = new List<NavigationInput>(); var exits = 0;
        host.Input += inputs.Add; host.ExitRequested += () => exits++;
        using (var surface = new InputWindow(host, passive: true) { Bounds = new(100, 100, 320, 240), Opacity = 0 })
        {
            SendOwnMessage(surface.Handle, 0x20A, 1 << 16, 0);
            SendOwnMessage(surface.Handle, 0x20E, unchecked(-40 << 16), 0);
            if (inputs.Count != 0) throw new InvalidOperationException("The toolbar captured unmodified window wheel messages.");
            if (surface.Visible || surface.TopMost || surface.ShowInTaskbar || surface.Opacity > .04)
                throw new InvalidOperationException("Touch fixture unexpectedly became a visible or topmost surface.");
        }
        var pointer = new PointD(-170, 120);
        if (host.AcceptWheel(120, false, false, true, false, pointer) || host.AcceptWheel(1, true, false, true, true, pointer)
            || !host.AcceptWheel(1, false, false, true, true, pointer) || !host.AcceptWheel(-40, true, true, true, true, pointer)
            || inputs.Count != 2 || inputs[0].Kind != NavigationInputKind.Wheel || inputs[0].WheelDelta != 1
            || inputs[1].Kind != NavigationInputKind.HorizontalWheel || inputs[1].WheelDelta != -40
            || inputs.Any(input => input.ScreenAnchor != pointer))
            throw new InvalidOperationException("Touchpad receiver lost precision, modifiers or the physical display anchor.");
        inputs.Clear();
        foreach (var width in new[] { 320, 440, 860 })
        {
            using var tools = host.CreateTools(new(-800, 100, width, 600), passive: true); tools.Opacity = 0; tools.Show();
            var buttons = tools.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<Button>().ToArray();
            if (buttons.Length != 2) throw new InvalidOperationException("Touch toolbar must expose two actions.");
            if (buttons.Any(button => !button.Parent!.ClientRectangle.Contains(button.Bounds)))
                throw new InvalidOperationException($"Touch buttons overflow at width {width}.");
            if (tools.TopMost || tools.FormBorderStyle != FormBorderStyle.None)
                throw new InvalidOperationException("The passive touch fixture must be borderless and non-topmost.");
            var roles = RhineTheme.Current;
            var expectedBackground = SystemInformation.HighContrast ? SystemColors.Window : roles.SurfaceElevated;
            var expectedText = SystemInformation.HighContrast ? SystemColors.WindowText : roles.InkPrimary;
            if (tools.BackColor != expectedBackground || tools.ForeColor != expectedText
                || buttons.Any(button => button.BackColor != expectedBackground || button.ForeColor != expectedText))
                throw new InvalidOperationException($"Touch toolbar did not use the current display and accessibility colors at width {width}.");
            foreach (var button in buttons)
                if (TextRenderer.MeasureText(button.Text, button.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width > button.ClientSize.Width - 12)
                    throw new InvalidOperationException("Touch action text would wrap or be clipped.");
            using var image = new Bitmap(tools.Width, tools.Height);
            tools.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(output, $"touch-tools-{width}.png"));
            foreach (var button in buttons) button.PerformClick();
            tools.Close(); System.Windows.Forms.Application.DoEvents();
        }
        if (exits != 6 || inputs.Count != 3 || WindowEventListener.ForegroundWindow != foreground)
            throw new InvalidOperationException("Touch toolbar lost commands or activated during an invisible fixture.");
        Console.WriteLine("PASS Touch feedback preserves ordinary wheel input and routes the precision canvas chord without activation.");
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendOwnMessage(nint window, uint message, nint wParam, nint lParam);
}
