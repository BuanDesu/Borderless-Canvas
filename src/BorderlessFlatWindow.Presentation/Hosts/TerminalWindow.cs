using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BorderlessFlatWindow.Core;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Presentation.Views;

namespace BorderlessFlatWindow.Presentation.Hosts;

/// <summary>Native top-level WPF window host for TerminalShellView with Win11 DWM backdrop capability.</summary>
public sealed class TerminalWindow : IDisposable
{
    private readonly Window window;
    private readonly TerminalShellView view;
    private readonly Func<nint, bool, bool> configureBackdrop;
    private bool closed, disposing;

    public event EventHandler? Closed;
    public bool IsClosed => closed;
    public bool NativeBackdropAccepted { get; private set; }
    public nint Handle => closed ? 0 : new WindowInteropHelper(window).EnsureHandle();

    public TerminalWindow(TerminalShellView view, PixelRect bounds, Func<nint, bool, bool> configureBackdrop, ImageSource? icon = null)
    {
        this.view = view;
        this.configureBackdrop = configureBackdrop;
        window = new Window
        {
            Title = ProductBrand.Name,
            Icon = icon,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            AllowsTransparency = false,
            Background = Brushes.Transparent,
            Left = bounds.Left,
            Top = bounds.Top,
            Width = Math.Max(540, bounds.Width),
            Height = Math.Max(460, bounds.Height),
            MinWidth = 420,
            MinHeight = 420,
            Content = view
        };
        window.SourceInitialized += (_, _) => InitializeWindow();
        window.SizeChanged += (_, _) => EnsureLayout();
        window.Closed += (_, _) =>
        {
            if (closed) return;
            closed = true;
            view.Dispose();
            window.Content = null;
            Closed?.Invoke(this, EventArgs.Empty);
            Closed = null;
        };
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(window);
    }

    private void InitializeWindow()
    {
        var handle = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = Colors.Transparent;
        NativeBackdropAccepted = configureBackdrop(handle, !SystemParameters.HighContrast);
        view.ConfigureBackdrop(NativeBackdropAccepted, SystemParameters.HighContrast);
        EnsureLayout();
    }

    public void EnsureLayout()
    {
        if (closed) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || !GetClientRect(handle, out var rect)) return;
        var w = Math.Max(1, rect.Right);
        var h = Math.Max(1, rect.Bottom);
        view.SetViewport(w, h, Math.Max(1, (int)GetDpiForWindow(handle)) / 96d);
    }

    public void Show(bool activate = true)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        window.ShowActivated = activate;
        window.Show();
        EnsureLayout();
        if (activate && !closed) window.Activate();
    }

    public void Close() { if (!closed) window.Close(); }

    public void Dispose()
    {
        if (closed || disposing) return;
        disposing = true;
        try { window.Close(); }
        finally { if (!closed) view.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { internal int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(nint window, out NativeRect bounds);
}
