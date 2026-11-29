namespace MkwOnline.Core;

/// <summary>
/// Fenêtre « zoom » : l'interface est dessinée pour une taille de base (1280 × 800, un rectangle 16:10)
/// et grossit d'un bloc. Quand on tire un bord ou un coin, la fenêtre garde ce ratio.
/// </summary>
public static class WindowZoom
{
    public const double BaseWidth = 1280;
    public const double BaseHeight = 800;
    public const double Ratio = BaseWidth / BaseHeight;

    /// <summary>Bords de Windows pendant un redimensionnement (WM_SIZING).</summary>
    public enum Edge { Left = 1, Right = 2, Top = 3, TopLeft = 4, TopRight = 5, Bottom = 6, BottomLeft = 7, BottomRight = 8 }

    /// <summary>
    /// Rectangle corrigé pour garder le ratio. Le côté tiré reste sous la souris, le côté opposé ne bouge pas.
    /// Haut ou bas : la hauteur décide. Ailleurs (gauche, droite, coins) : la largeur décide.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) KeepRatio(Edge edge, int left, int top, int right, int bottom, int minWidth)
    {
        var width = right - left;
        var height = bottom - top;
        if (edge is Edge.Top or Edge.Bottom) width = (int)Math.Round(height * Ratio);
        width = Math.Max(width, minWidth);
        height = (int)Math.Round(width / Ratio);

        if (edge is Edge.Left or Edge.TopLeft or Edge.BottomLeft) left = right - width;
        else right = left + width;
        if (edge is Edge.Top or Edge.TopLeft or Edge.TopRight) top = bottom - height;
        else bottom = top + height;
        return (left, top, right, bottom);
    }

    /// <summary>
    /// Zoom de départ : taille normale (1), réduite seulement si l'écran est trop petit (85 % de la zone libre au plus).
    /// Jamais agrandi tout seul : sur un grand écran, tout deviendrait géant.
    /// </summary>
    /// <summary>
    /// Largeur à garder pour la prochaine ouverture : celle de la fenêtre en taille normale, sinon sa largeur « normale »
    /// mémorisée par Windows (réduite ou agrandie). Null si la valeur n'a pas de sens : Windows renvoie « l'infini »
    /// pour une fenêtre déjà fermée, et un réglage infini ne peut pas être enregistré.
    /// </summary>
    public static double? WidthToRemember(bool isNormal, double actualWidth, double restoreWidth)
    {
        var w = isNormal ? actualWidth : restoreWidth;
        return double.IsFinite(w) && w > 0 ? w : null;
    }

    public static double StartScale(double workWidth, double workHeight)
        => Math.Clamp(Math.Min(workWidth * 0.85 / BaseWidth, workHeight * 0.85 / BaseHeight), 0.6, 1.0);

    /// <summary>
    /// Largeur à l'ouverture : celle de la dernière fois si elle tient encore sur l'écran, sinon la taille de départ.
    /// </summary>
    public static double StartWidth(double? savedWidth, double minWidth, double workWidth, double workHeight)
    {
        if (savedWidth is { } w && double.IsFinite(w) && w >= minWidth && w <= workWidth && w / Ratio <= workHeight) return w;
        return BaseWidth * StartScale(workWidth, workHeight);
    }
}
