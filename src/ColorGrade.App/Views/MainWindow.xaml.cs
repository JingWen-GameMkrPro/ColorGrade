using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ColorGrade.App.Helpers;
using ColorGrade.App.ViewModels;
using ColorGrade.Core.Models;

namespace ColorGrade.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    // Viewport pan state
    private bool _isPanning;
    private bool _isFitMode = true;
    private Point _panStartMouse;
    private Point _panStartOffset;

    // Feature drag-and-drop reorder state
    private Point _dragStartPoint;
    private FeatureNodeViewModel? _dragSourceNode;
    private bool _isDraggingFeature;
    private int _dropInsertIndex = -1;

    private bool _spaceCompareActive;

    public MainWindow()
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);

        _vm = new MainViewModel();
        DataContext = _vm;

        _vm.EditShaderRequested += (_, def) => OpenShaderEditor(def);
        _vm.ExternalEditRequested += (_, def) => ExternalEditorPickerDialog.PromptAndLaunch(this, def.FilePath, App.Settings);
        _vm.FitZoomRequested += (_, _) => FitImageToViewport();

        Closed += (_, _) => _vm.Dispose();
        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewKeyUp += OnWindowPreviewKeyUp;
        SizeChanged += (_, _) =>
        {
            if (_vm.HasImage && _vm.ZoomText == "符合")
            {
                FitImageToViewport();
            }
        };
    }

    // =========================================================================
    // Keyboard Shortcuts
    // =========================================================================

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            _vm.OpenImageCommand.Execute(null);
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            _vm.SaveImageCommand.Execute(null);
        }
        else if (e.Key == Key.S && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            _vm.SaveImageAsCommand.Execute(null);
        }
        else if (e.Key == Key.D0 && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            FitImageToViewport();
        }
        else if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _vm.ReloadShadersCommand.Execute(null);
        }
        else if (e.Key == Key.Space && !e.IsRepeat && _vm.HasImage && Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            _spaceCompareActive = true;
            _vm.IsComparingOriginal = true;
        }
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _spaceCompareActive)
        {
            e.Handled = true;
            _spaceCompareActive = false;
            _vm.IsComparingOriginal = false;
        }
    }

    // =========================================================================
    // Feature Dialog & Shader Editor
    // =========================================================================

    private void OnThemeSettingsClick(object sender, RoutedEventArgs e)
    {
        var win = new ThemeSettingsWindow(App.Settings) { Owner = this };
        win.ShowDialog();
    }

    private void OnManageCommonLibrariesClick(object sender, RoutedEventArgs e)
    {
        var dialog = new CommonLibraryManagerDialog(_vm.Repository) { Owner = this };
        dialog.ShowDialog();
    }

    private void OnEditTemplateClick(object sender, RoutedEventArgs e)
    {
        var editor = new ShaderEditorWindow(_vm.Repository) { Owner = this };
        editor.ShowDialog();
    }

    private void OnAddFeatureClick(object sender, RoutedEventArgs e)
    {
        var dialog = new AddFeatureDialog(_vm.Repository) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.SelectedFeature is not null)
        {
            _vm.AddFeature(dialog.SelectedFeature, markDirty: true);
            if (dialog.ShouldOpenEditor)
            {
                OpenShaderEditor(dialog.SelectedFeature);
            }
        }
    }

    private void OpenShaderEditor(FeatureDefinition definition)
    {
        var editor = new ShaderEditorWindow(_vm.Repository, definition) { Owner = this };
        editor.Show();
    }

    // =========================================================================
    // Feature Card Drag-and-Drop Reordering
    // =========================================================================

    private void OnFeatureCardMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Do not initiate card drag when interacting with sliders, buttons, toggles, or textboxes.
        if (IsInteractiveControl(e.OriginalSource as DependencyObject))
        {
            _dragSourceNode = null;
            return;
        }

        if (sender is FrameworkElement { DataContext: FeatureNodeViewModel node })
        {
            _dragStartPoint = e.GetPosition(FeatureScrollViewer);
            _dragSourceNode = node;
            _isDraggingFeature = false;
        }
    }

    private void OnFeatureCardMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragSourceNode is null || e.LeftButton != MouseButtonState.Pressed || _isDraggingFeature)
        {
            return;
        }

        var current = e.GetPosition(FeatureScrollViewer);
        var diff = current - _dragStartPoint;
        if (Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance &&
            Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance)
        {
            return;
        }

        _isDraggingFeature = true;
        var dragged = _dragSourceNode;
        _dragSourceNode = null;

        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(FeatureNodeViewModel), dragged), DragDropEffects.Move);
        }
        finally
        {
            _isDraggingFeature = false;
            DropIndicatorLine.Visibility = Visibility.Collapsed;
            _dropInsertIndex = -1;
        }
    }

    private void OnFeatureStackDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(FeatureNodeViewModel)))
        {
            e.Effects = DragDropEffects.None;
            DropIndicatorLine.Visibility = Visibility.Collapsed;
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        var posInStack = e.GetPosition(DropIndicatorCanvas);
        ComputeDropTarget(posInStack.Y, out int insertIndex, out double lineY);
        _dropInsertIndex = insertIndex;

        DropIndicatorLine.Width = Math.Max(40, DropIndicatorCanvas.ActualWidth - 24);
        Canvas.SetLeft(DropIndicatorLine, 12);
        Canvas.SetTop(DropIndicatorLine, Math.Clamp(lineY, 2, Math.Max(2, DropIndicatorCanvas.ActualHeight - 5)));
        DropIndicatorLine.Visibility = Visibility.Visible;
    }

    private void OnFeatureStackDrop(object sender, DragEventArgs e)
    {
        DropIndicatorLine.Visibility = Visibility.Collapsed;

        if (!e.Data.GetDataPresent(typeof(FeatureNodeViewModel)))
        {
            return;
        }

        if (e.Data.GetData(typeof(FeatureNodeViewModel)) is FeatureNodeViewModel dragged)
        {
            int oldIndex = _vm.FeatureStack.IndexOf(dragged);
            if (oldIndex >= 0 && _dropInsertIndex >= 0)
            {
                int targetIndex = _dropInsertIndex > oldIndex ? _dropInsertIndex - 1 : _dropInsertIndex;
                _vm.MoveFeature(oldIndex, targetIndex);
            }
        }

        _dropInsertIndex = -1;
        e.Handled = true;
    }

    private void ComputeDropTarget(double pointerY, out int insertIndex, out double indicatorY)
    {
        insertIndex = _vm.FeatureStack.Count;
        indicatorY = 10;

        for (int i = 0; i < _vm.FeatureStack.Count; i++)
        {
            if (FeatureStackControl.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement container)
            {
                var topLeft = container.TranslatePoint(new Point(0, 0), DropIndicatorCanvas);
                double midY = topLeft.Y + container.ActualHeight * 0.5;
                if (pointerY < midY)
                {
                    insertIndex = i;
                    indicatorY = topLeft.Y - 4;
                    return;
                }
                indicatorY = topLeft.Y + container.ActualHeight + 3;
            }
        }
    }

    private static bool IsInteractiveControl(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or Slider or Thumb or TextBox or ScrollBar)
            {
                return true;
            }
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    // =========================================================================
    // Direct Numeric Parameter Input Handlers
    // =========================================================================

    private void OnParamTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;

        if (e.Key == Key.Enter)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            box.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void OnParamTextBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.Dispatcher.BeginInvoke(() => box.SelectAll());
        }
    }

    // =========================================================================
    // Viewport Drag-and-Drop Image Open, Zoom, Pan, and Pixel Inspector
    // =========================================================================

    private void OnViewportDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnViewportDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            _vm.LoadImageFromPath(files[0]);
            e.Handled = true;
        }
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_vm.HasImage && _isFitMode)
        {
            FitImageToViewport();
        }
    }

    private void OnFitZoomClick(object sender, RoutedEventArgs e) => FitImageToViewport();

    private void OnActualZoomClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasImage) return;
        _isFitMode = false;
        double viewW = ViewportContainer.ActualWidth;
        double viewH = ViewportContainer.ActualHeight;
        ImageScale.ScaleX = 1.0;
        ImageScale.ScaleY = 1.0;
        ImageTranslate.X = (viewW - _vm.ImageWidth) * 0.5;
        ImageTranslate.Y = (viewH - _vm.ImageHeight) * 0.5;
        _vm.ZoomLevel = 1.0;
        UpdateBitmapScalingMode(1.0);
    }

    private void FitImageToViewport()
    {
        if (!_vm.HasImage || _vm.ImageWidth <= 0 || _vm.ImageHeight <= 0) return;

        double viewW = ViewportContainer.ActualWidth;
        double viewH = ViewportContainer.ActualHeight;
        if (viewW < 20 || viewH < 20)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, FitImageToViewport);
            return;
        }

        double availW = Math.Max(40, viewW - 36);
        double availH = Math.Max(40, viewH - 36);
        double scale = Math.Min(availW / _vm.ImageWidth, availH / _vm.ImageHeight);
        scale = Math.Clamp(scale, 0.02, 16.0);

        ImageScale.ScaleX = scale;
        ImageScale.ScaleY = scale;
        ImageTranslate.X = (viewW - _vm.ImageWidth * scale) * 0.5;
        ImageTranslate.Y = (viewH - _vm.ImageHeight * scale) * 0.5;
        _isFitMode = true;
        _vm.ZoomLevel = scale;
        _vm.ZoomText = "符合";
        UpdateBitmapScalingMode(scale);
    }

    private void UpdateBitmapScalingMode(double scale)
    {
        RenderOptions.SetBitmapScalingMode(
            ViewportImage,
            scale >= 4.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_vm.HasImage) return;
        _isFitMode = false;

        Point mouse = e.GetPosition(ViewportCanvas);
        double oldScale = Math.Max(0.001, ImageScale.ScaleX);
        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        double newScale = Math.Clamp(oldScale * factor, 0.02, 16.0);

        double imgX = (mouse.X - ImageTranslate.X) / oldScale;
        double imgY = (mouse.Y - ImageTranslate.Y) / oldScale;

        ImageScale.ScaleX = newScale;
        ImageScale.ScaleY = newScale;
        ImageTranslate.X = mouse.X - imgX * newScale;
        ImageTranslate.Y = mouse.Y - imgY * newScale;

        _vm.ZoomLevel = newScale;
        UpdateBitmapScalingMode(newScale);
        e.Handled = true;
    }

    private void OnViewportMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.HasImage) return;
        if (e.ClickCount == 2)
        {
            FitImageToViewport();
            return;
        }
        _isPanning = true;
        _panStartMouse = e.GetPosition(ViewportCanvas);
        _panStartOffset = new Point(ImageTranslate.X, ImageTranslate.Y);
        ViewportContainer.CaptureMouse();
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_vm.HasImage) return;

        Point pt = e.GetPosition(ViewportCanvas);
        if (_isPanning && e.LeftButton == MouseButtonState.Pressed)
        {
            var delta = pt - _panStartMouse;
            if (Math.Abs(delta.X) > 1 || Math.Abs(delta.Y) > 1)
            {
                _isFitMode = false;
            }
            ImageTranslate.X = _panStartOffset.X + delta.X;
            ImageTranslate.Y = _panStartOffset.Y + delta.Y;
        }

        double scale = Math.Max(0.001, ImageScale.ScaleX);
        int px = (int)Math.Floor((pt.X - ImageTranslate.X) / scale);
        int py = (int)Math.Floor((pt.Y - ImageTranslate.Y) / scale);
        _vm.UpdateHoveredPixel(px, py);
    }

    private void OnViewportMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            ViewportContainer.ReleaseMouseCapture();
        }
    }

    private void OnViewportMouseLeave(object sender, MouseEventArgs e)
    {
        _vm.ClearHoveredPixel();
    }
}
