using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PolarionMcp.ManagerTests;

/// <summary>
/// One STA thread with the Manager's <see cref="Application"/> (themes, styles, converters) for all
/// tests: WPF allows one application per process and needs STA.
/// </summary>
internal static class Wpf
{
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    public static BindingErrors Errors { get; } = new();

    /// <summary>Exceptions on the UI thread; handled so the thread keeps serving the other tests.</summary>
    public static List<string> Unhandled { get; } = [];

    public static Task<T> Run<T>(Func<T> work) => Ui.Value.InvokeAsync(work).Task;

    public static Task Run(Action work) => Ui.Value.InvokeAsync(work).Task;

    public static Task<T> RunAsync<T>(Func<Task<T>> work) => Ui.Value.InvokeAsync(work).Task.Unwrap();

    public static Task RunAsync(Func<Task> work) => Ui.Value.InvokeAsync(work).Task.Unwrap();

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                var app = new PolarionMcp.Manager.App { ShutdownMode = ShutdownMode.OnExplicitShutdown, IsTestHost = true };
                app.InitializeComponent();
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Listeners.Add(Errors);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
                Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
                {
                    lock (Unhandled)
                    {
                        Unhandled.Add(e.Exception.ToString());
                    }

                    e.Handled = true;
                };
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                ready.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "WPF test UI",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    /// <summary>Lets bindings, layout and posted work run.</summary>
    public static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
    }

    /// <summary>
    /// Shows the window off-screen, lays it out and returns its content as a PNG (96 dpi × scale). With
    /// <paramref name="size"/>, the content is laid out at that size, independent of the runner's screen,
    /// which caps the window itself.
    /// </summary>
    public static byte[] Render(Window window, double scale = 1.0, Size? size = null)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.Show();
        window.UpdateLayout();
        Settle();
        // The window's root visual (below the non-client area) keeps the content's margins.
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var stretch = Stretch.Fill;
        if (size is { } s && window.Content is FrameworkElement page)
        {
            page.Width = s.Width;
            page.Height = s.Height;
            page.UpdateLayout();
            Settle();
            // The window arranges its content into its own (capped) size, which clips the page. Arrange it
            // once more at full size right before rendering, so nothing is clipped or scaled.
            page.Measure(s);
            page.Arrange(new Rect(s));
            content = page;
            stretch = Stretch.None;
        }
        else
        {
            content.UpdateLayout();
        }

        var width = (int)Math.Ceiling(content.ActualWidth * scale);
        var height = (int)Math.Ceiling(content.ActualHeight * scale);
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            // Full-size pages: the page itself at 1:1 from its top left; otherwise the content stretched as before.
            var brush = stretch == Stretch.None
                ? new VisualBrush(content)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(0, 0, content.ActualWidth, content.ActualHeight),
                }
                : new VisualBrush(content);
            dc.DrawRectangle(brush, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }

        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}

/// <summary>Collects WPF binding errors (path not found, conversion failures).</summary>
internal sealed class BindingErrors : TraceListener
{
    private readonly List<string> _errors = [];

    public IReadOnlyList<string> Take()
    {
        lock (_errors)
        {
            var copy = _errors.ToList();
            _errors.Clear();
            return copy;
        }
    }

    public override void Write(string? message)
    {
    }

    public override void WriteLine(string? message)
    {
        if (message is not null)
        {
            lock (_errors)
            {
                _errors.Add(message);
            }
        }
    }
}
