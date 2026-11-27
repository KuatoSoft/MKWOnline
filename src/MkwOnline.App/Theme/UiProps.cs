using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MkwOnline.App.Theme;

/// <summary>
/// Barres de signal comme dans les jeux : 4 barres de hauteur croissante.
/// 4 ou 3 barres en vert, 2 en orange, 1 en rouge, 0 = inconnu (tout en gris).
/// </summary>
public sealed class SignalBars : FrameworkElement
{
    public static readonly DependencyProperty BarsProperty = DependencyProperty.Register(nameof(Bars), typeof(int), typeof(SignalBars),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Bars
    {
        get => (int)GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    private const double BarWidth = 4, Gap = 2.5, FullHeight = 16;

    protected override Size MeasureOverride(Size availableSize) => new(4 * BarWidth + 3 * Gap, FullHeight);

    protected override void OnRender(DrawingContext dc)
    {
        var on = (Brush?)TryFindResource(Bars switch { >= 3 => "Ok", 2 => "Warn", _ => "Bad" }) ?? Brushes.Green;
        var off = (Brush?)TryFindResource("Line2") ?? Brushes.Gray;
        for (var i = 0; i < 4; i++)
        {
            var height = FullHeight * (i + 1) / 4;
            var rect = new Rect(i * (BarWidth + Gap), FullHeight - height, BarWidth, height);
            dc.DrawRoundedRectangle(i < Bars ? on : off, null, rect, 1.2, 1.2);
        }
    }
}

/// <summary>Icône au trait de la maquette : une géométrie 24 x 24 dessinée à la taille voulue.</summary>
public sealed class Icon : Control
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Icon));

    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register(nameof(Size), typeof(double), typeof(Icon), new PropertyMetadata(18.0));

    static Icon() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(typeof(Icon)));

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }
}

/// <summary>Propriétés jointes utilisées par les modèles de contrôles (arrondi, couleur d'icône de menu, ton d'état).</summary>
public static class Ui
{
    /// <summary>Arrondi des boutons et des champs (9 par défaut, comme la maquette).</summary>
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(CornerRadius), typeof(Ui), new FrameworkPropertyMetadata(new CornerRadius(9), FrameworkPropertyMetadataOptions.Inherits));

    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius v) => o.SetValue(RadiusProperty, v);

    /// <summary>Couleur de l'icône d'un élément de menu : bleue quand l'élément est sélectionné.</summary>
    public static readonly DependencyProperty IconBrushProperty = DependencyProperty.RegisterAttached(
        "IconBrush", typeof(Brush), typeof(Ui), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static Brush? GetIconBrush(DependencyObject o) => (Brush?)o.GetValue(IconBrushProperty);
    public static void SetIconBrush(DependencyObject o, Brush? v) => o.SetValue(IconBrushProperty, v);
}
