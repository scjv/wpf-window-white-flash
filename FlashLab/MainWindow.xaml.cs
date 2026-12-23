using System.Windows;
using System.Windows.Media;

namespace FlashLab;

public partial class MainWindow : Window
{
    private readonly HashSet<string> _steps = [];

    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>The first measure, arrange and render pass; the "state" mode logs them.</summary>
    internal event Action<string>? Step;

    protected override Size MeasureOverride(Size availableSize)
    {
        First("Measure");
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        First("Arrange");
        return base.ArrangeOverride(arrangeBounds);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        First("OnRender");
        base.OnRender(drawingContext);
    }

    private void First(string step)
    {
        if (Step is { } log && _steps.Add(step)) log(step);
    }
}
