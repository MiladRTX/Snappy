using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Snappy.Interop;
using Snappy.Output;
using Snappy.Ui;

namespace Snappy.Editor;

/// <summary>
/// Snappy's own image editor: draw on a capture, blur parts of it, crop it, pick colors, then
/// copy or save the result at the capture's native resolution.
/// </summary>
internal partial class EditorWindow : Window
{
    static readonly (EditorTool Tool, string Icon, string Name, Key Key)[] ToolList =
    [
        (EditorTool.Pen, "Icon.Pen", "Pen", Key.P),
        (EditorTool.Highlighter, "Icon.Highlighter", "Highlighter", Key.H),
        (EditorTool.Line, "Icon.Line", "Line", Key.L),
        (EditorTool.Arrow, "Icon.Arrow", "Arrow", Key.A),
        (EditorTool.Rectangle, "Icon.Rectangle", "Rectangle", Key.R),
        (EditorTool.Ellipse, "Icon.Ellipse", "Ellipse", Key.E),
        (EditorTool.Text, "Icon.Text", "Text", Key.T),
        (EditorTool.Blur, "Icon.Blur", "Blur (pixelate an area)", Key.B),
        (EditorTool.Crop, "Icon.Region", "Crop", Key.C),
        (EditorTool.Eyedropper, "Icon.Eyedropper", "Pick a color from the image", Key.I),
    ];

    static readonly string[] Presets = ["#EF4444", "#F97316", "#FACC15", "#22C55E", "#3B82F6", "#A855F7", "#FFFFFF", "#09090B"];

    /// <summary>Stroke thickness in image pixels, and the size of the dot that stands for it.</summary>
    static readonly (double Size, double Dot)[] SizeList = [(2, 4), (4, 7), (8, 10), (16, 14)];

    const double MinZoom = 0.05, MaxZoom = 32;

    readonly EditorDocument _document;
    readonly Dictionary<EditorTool, RadioButton> _toolButtons = [];
    readonly DispatcherTimer _noteExpiry = new() { Interval = TimeSpan.FromSeconds(2.5) };
    string? _filePath;
    EditorTool _toolBeforeEyedropper = EditorTool.Arrow;
    Point? _textOrigin;
    double _zoom = 1;

    public EditorWindow(BitmapSource image, string? filePath)
    {
        InitializeComponent();
        _filePath = filePath;
        _document = new EditorDocument(image);
        _document.Changed += ShowState;
        Surface.Document = _document;

        BuildTools();
        BuildSizes();
        BuildSwatches();
        HexColor.TryParse(Presets[0], out var red);
        SetColor(red);
        SelectTool(EditorTool.Arrow);

        Surface.TextRequested += BeginText;
        Surface.ColorPicked += color =>
        {
            SetColor(color);
            Note($"Picked {HexColor.Format(color)}");
            SelectTool(_toolBeforeEyedropper);
        };
        Surface.Hovered += ShowHover;
        Palette.ColorChanged += SetColor;
        // Clicking the picture ends typing in a text box (the hex box, or text on the picture).
        Surface.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (Keyboard.FocusedElement is TextBox) EndTyping();
        };

        _noteExpiry.Tick += (_, _) =>
        {
            _noteExpiry.Stop();
            NoteText.Text = "";
        };

        // Roomy enough for the picture, within the screen.
        Width = Math.Clamp(image.PixelWidth + 140, MinWidth + 80, SystemParameters.WorkArea.Width * 0.9);
        Height = Math.Clamp(image.PixelHeight + 180, MinHeight + 80, SystemParameters.WorkArea.Height * 0.9);

        Theme.Changed += MatchTitleBar;
        SourceInitialized += (_, _) => MatchTitleBar();
        Loaded += (_, _) => Fit(onlyShrink: true);
        DpiChanged += (_, _) => SetZoom(_zoom);
        Closed += (_, _) => Theme.Changed -= MatchTitleBar;
        PreviewKeyDown += OnKeyDown;

        SetZoom(1);
        ShowState();
    }

    /// <summary>Opens a capture in a new editor window.</summary>
    public static void Open(BitmapSource image, string? filePath)
    {
        var window = new EditorWindow(image, filePath);
        window.Show();
        window.Activate();
    }

    // Building the tool rail and top bar

    void BuildTools()
    {
        foreach (var (tool, icon, name, key) in ToolList)
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("EditorTool"),
                GroupName = "Tool",
                Margin = new Thickness(0, 1, 0, 1),
                ToolTip = $"{name} ({key})",
                Content = new GlyphIcon { Width = 16, Height = 16, Glyph = (Glyph)FindResource(icon) },
            };
            button.Click += (_, _) => SelectTool(tool);
            _toolButtons[tool] = button;
            Tools.Children.Add(button);
        }
    }

    void BuildSizes()
    {
        foreach (var (size, dot) in SizeList)
        {
            var mark = new System.Windows.Shapes.Ellipse { Width = dot, Height = dot };
            mark.SetBinding(System.Windows.Shapes.Shape.FillProperty,
                new Binding(nameof(Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
            var button = new RadioButton
            {
                Style = (Style)FindResource("EditorTool"),
                GroupName = "Size",
                Width = 30,
                Height = 30,
                ToolTip = $"{size} px",
                Content = mark,
                IsChecked = size == Surface.StrokeSize,
            };
            button.Checked += (_, _) =>
            {
                Surface.StrokeSize = size;
                if (_textOrigin is not null) TextEntry.FontSize = Surface.FontSize;
            };
            Sizes.Children.Add(button);
        }
    }

    void BuildSwatches()
    {
        foreach (var hex in Presets)
        {
            HexColor.TryParse(hex, out var color);
            var button = new Button { Style = (Style)FindResource("EditorSwatch"), Background = new SolidColorBrush(color), ToolTip = hex };
            button.Click += (_, _) => SetColor(color);
            Swatches.Children.Add(button);
        }
    }

    // Tools and color

    void SelectTool(EditorTool tool)
    {
        CommitText();
        if (tool == EditorTool.Eyedropper && Surface.Tool != EditorTool.Eyedropper) _toolBeforeEyedropper = Surface.Tool;
        Surface.Tool = tool;
        _toolButtons[tool].IsChecked = true;
    }

    void SetColor(Color color)
    {
        Surface.Color = color;
        CurrentColor.Color = color;
        HexBox.Text = HexColor.Format(color);
        Palette.Color = color; // typing a hex code while the palette is open moves its markers
        if (_textOrigin is not null) TextEntry.Foreground = TextEntry.CaretBrush = new SolidColorBrush(color);
    }

    void OnCurrentColorClick(object sender, RoutedEventArgs e)
    {
        Palette.Color = Surface.Color;
        PalettePopup.IsOpen = true;
    }

    void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Escape) HexBox.Text = HexColor.Format(Surface.Color);
        EndTyping();
        e.Handled = true;
    }

    void OnHexLostFocus(object sender, KeyboardFocusChangedEventArgs e) => ApplyHex();

    void ApplyHex()
    {
        if (HexColor.TryParse(HexBox.Text, out var color)) SetColor(color);
        else HexBox.Text = HexColor.Format(Surface.Color);
    }

    /// <summary>Applies what was being typed (a color, or text on the picture) and gives the keys back to the shortcuts.</summary>
    void EndTyping()
    {
        CommitText();
        ApplyHex();
        Keyboard.ClearFocus();
    }

    // Text on the picture

    void BeginText(Point imagePoint)
    {
        CommitText();
        double size = Surface.FontSize;
        // The click lands on the middle of the first line.
        var origin = new Point(Math.Round(imagePoint.X), Math.Round(imagePoint.Y - size * 0.66));
        _textOrigin = origin;
        var crop = _document.Crop;
        Canvas.SetLeft(TextEntry, origin.X - crop.X - 2); // a TextBox insets its text by 2
        Canvas.SetTop(TextEntry, origin.Y - crop.Y);
        TextEntry.FontSize = size;
        TextEntry.Foreground = TextEntry.CaretBrush = new SolidColorBrush(Surface.Color);
        TextEntry.Text = "";
        TextEntry.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => TextEntry.Focus());
    }

    /// <summary>Puts the text being typed onto the picture.</summary>
    void CommitText()
    {
        if (_textOrigin is not { } origin) return;
        _textOrigin = null;
        string text = TextEntry.Text.TrimEnd();
        TextEntry.Visibility = Visibility.Collapsed;
        if (text.Trim().Length > 0) _document.Add(new TextShape(origin, text, Surface.Color, TextEntry.FontSize));
    }

    void OnTextEntryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            TextEntry.Text = "";
            EndTyping();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            EndTyping(); // Enter finishes; Shift+Enter starts a new line
            e.Handled = true;
        }
    }

    void OnTextEntryLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitText();

    // Keyboard

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return; // typing, not shortcuts
        var modifiers = Keyboard.Modifiers;
        bool handled = true;
        if (modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z: _document.Undo(); break;
                case Key.Y: _document.Redo(); break;
                case Key.C: Copy(); break;
                case Key.S: Save(); break;
                case Key.D0 or Key.NumPad0: Fit(onlyShrink: false); break;
                case Key.D1 or Key.NumPad1: SetZoom(1); break;
                case Key.OemPlus or Key.Add: SetZoom(_zoom * 1.25); break;
                case Key.OemMinus or Key.Subtract: SetZoom(_zoom / 1.25); break;
                default: handled = false; break;
            }
        }
        else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            switch (e.Key)
            {
                case Key.Z: _document.Redo(); break;
                case Key.S: SaveAs(); break;
                default: handled = false; break;
            }
        }
        else if (modifiers == ModifierKeys.None && e.Key == Key.Escape)
        {
            Surface.Cancel();
        }
        else if (modifiers == ModifierKeys.None && ToolList.Any(t => t.Key == e.Key))
        {
            SelectTool(ToolList.First(t => t.Key == e.Key).Tool);
        }
        else
        {
            handled = false;
        }
        e.Handled = handled;
    }

    // Undo, copy, save

    void OnUndoClick(object sender, RoutedEventArgs e) => _document.Undo();

    void OnRedoClick(object sender, RoutedEventArgs e) => _document.Redo();

    void OnCopyClick(object sender, RoutedEventArgs e) => Copy();

    void OnSaveClick(object sender, RoutedEventArgs e) => Save();

    void OnSaveAsClick(object sender, RoutedEventArgs e) => SaveAs();

    async void Copy()
    {
        CommitText();
        var image = _document.Render();
        try
        {
            await CaptureOutput.CopyToClipboardAsync(image, CaptureOutput.EncodePng(image));
            Note("Copied to the clipboard");
        }
        catch (ExternalException)
        {
            Note("Couldn't copy: another app is using the clipboard");
        }
    }

    /// <summary>Snappy writes PNG; a picture that came from another format is saved as a new PNG file.</summary>
    bool Save() => _filePath is not null && Path.GetExtension(_filePath).Equals(".png", StringComparison.OrdinalIgnoreCase)
        ? WriteTo(_filePath)
        : SaveAs();

    bool SaveAs()
    {
        var settings = ((App)Application.Current).Settings;
        var dialog = new SaveFileDialog
        {
            Title = "Save image",
            Filter = "PNG image|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            FileName = _filePath is null ? FileNames.Format(settings.FileNamePattern, DateTime.Now) : Path.GetFileNameWithoutExtension(_filePath) + " (edited)",
            InitialDirectory = _filePath is null ? Environment.ExpandEnvironmentVariables(settings.SaveFolder) : Path.GetDirectoryName(_filePath),
        };
        return dialog.ShowDialog(this) == true && WriteTo(dialog.FileName);
    }

    bool WriteTo(string path)
    {
        CommitText();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, CaptureOutput.EncodePng(_document.Render()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log.Error("Save edited image", ex);
            MessageBox.Show(this, $"Couldn't save the image.\n\n{ex.Message}", "Snappy", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        _filePath = path;
        _document.MarkSaved();
        Note($"Saved {Path.GetFileName(path)}");
        return true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        CommitText();
        if (_document.IsModified)
        {
            var answer = MessageBox.Show(this, "Save your changes to this image?", "Snappy", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !Save())) e.Cancel = true;
        }
        base.OnClosing(e);
    }

    // Status bar and zoom

    void ShowState()
    {
        UndoButton.IsEnabled = _document.CanUndo;
        RedoButton.IsEnabled = _document.CanRedo;
        UndoButton.Opacity = _document.CanUndo ? 1 : 0.35;
        RedoButton.Opacity = _document.CanRedo ? 1 : 0.35;
        SizeText.Text = $"{_document.Crop.Width} × {_document.Crop.Height} px";
        string name = _filePath is null ? "Capture" : Path.GetFileName(_filePath);
        Title = $"{(_document.IsModified ? "• " : "")}{name} – Snappy";
    }

    void ShowHover(Point? imagePoint)
    {
        if (imagePoint is { } p && _document.PixelAt((int)Math.Floor(p.X), (int)Math.Floor(p.Y)) is { } color)
        {
            var crop = _document.Crop;
            HoverColor.Color = color;
            HoverSwatch.Visibility = Visibility.Visible;
            HoverText.Text = $"{(int)Math.Floor(p.X) - crop.X}, {(int)Math.Floor(p.Y) - crop.Y}   {HexColor.Format(color)}";
        }
        else
        {
            HoverSwatch.Visibility = Visibility.Collapsed;
            HoverText.Text = "";
        }
    }

    void Note(string text)
    {
        NoteText.Text = text;
        _noteExpiry.Stop();
        _noteExpiry.Start();
    }

    /// <summary>Sets how many screen pixels one image pixel takes: 1 is the capture's native size.</summary>
    void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        double scale = _zoom / VisualTreeHelper.GetDpi(this).DpiScaleX;
        ZoomTransform.ScaleX = ZoomTransform.ScaleY = scale;
        Surface.Zoom = scale;
        // Whole pixels when enlarged; smooth when shrunk.
        RenderOptions.SetBitmapScalingMode(Surface, _zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
    }

    /// <summary>Zooms so the whole picture fits the window; with <paramref name="onlyShrink"/>, never past 100%.</summary>
    void Fit(bool onlyShrink)
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double width = (Scroll.ActualWidth - 64) * dpi, height = (Scroll.ActualHeight - 64) * dpi;
        if (width <= 0 || height <= 0) return;
        double fit = Math.Min(width / _document.Crop.Width, height / _document.Crop.Height);
        SetZoom(onlyShrink ? Math.Min(1, fit) : fit);
    }

    void OnZoomInClick(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25);

    void OnZoomOutClick(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25);

    void OnFitClick(object sender, RoutedEventArgs e) => Fit(onlyShrink: false);

    void OnScrollWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        SetZoom(e.Delta > 0 ? _zoom * 1.25 : _zoom / 1.25);
        e.Handled = true;
    }

    void MatchTitleBar() => TitleBar.Match(this, Theme.IsDark, ((SolidColorBrush)FindResource("Snappy.Sidebar")).Color);
}
