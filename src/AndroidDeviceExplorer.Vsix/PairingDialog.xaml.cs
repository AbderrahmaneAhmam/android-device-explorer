using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using AndroidDeviceExplorer.Core.ViewModels;
using Microsoft.VisualStudio.PlatformUI;
using QRCoder;

namespace AndroidDeviceExplorer.Vsix;

public partial class PairingDialog : DialogWindow
{
    /// <summary>The white margin, in modules, that scanners need around a code.</summary>
    private const int QuietZone = 4;

    private readonly PairingViewModel _viewModel;

    public PairingDialog(PairingViewModel viewModel)
    {
        _viewModel = viewModel;
        PromptDialog.ApplyTheme(this, viewModel.Texts);
        InitializeComponent();
        DataContext = viewModel;
        viewModel.Connected += Close;
        viewModel.PropertyChanged += OnPropertyChanged;
        Loaded += (_, _) => viewModel.Start();
    }

    private void OnPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PairingViewModel.QrPayload))
        {
            QrImage.Source = _viewModel.QrPayload is { } payload ? Draw(payload) : null;
        }
    }

    private static ImageSource Draw(string payload)
    {
        using var data = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        var dark = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (var y = 0; y < rows.Count; y++)
        {
            for (var x = 0; x < rows[y].Count; x++)
            {
                if (rows[y][x])
                {
                    dark.Children.Add(new RectangleGeometry(new Rect(x, y, 1, 1)));
                }
            }
        }

        var background = new RectangleGeometry(new Rect(-QuietZone, -QuietZone, rows.Count + (2 * QuietZone), rows.Count + (2 * QuietZone)));
        var image = new DrawingImage(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.White, null, background),
                new GeometryDrawing(Brushes.Black, null, dark),
            },
        });
        image.Freeze();
        return image;
    }
}
