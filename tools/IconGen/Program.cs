// Icône de MKW Online : variante « hexa » (spirale hexagonale blanche sur carré arrondi bleu), choisie le 27/11/2026.
// La spirale part du centre (l'hôte) et s'enroule vers l'extérieur jusqu'à un nœud (un joueur, un serveur) :
// l'idée de la connexion, du réseau local, de la partie qui s'ouvre.
//
// Tout est décrit une seule fois, sur une grille 256 x 256, puis :
//   - écrit en SVG (le fichier vectoriel de référence) ;
//   - dessiné par WPF à chaque taille de l'icône, avec moins de détails aux petites tailles pour rester lisible.
//
// Usage : dotnet run --project tools\IconGen [-- <variante>]   (une de Design.Variants ; défaut : hexa, l'icône actuelle)
//         dotnet run --project tools\IconGen -- apercu        (planche out\propositions.html, l'icône de l'outil ne change pas)

using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// WPF dessine sur un thread STA.
var exit = 1;
var sta = new Thread(() => exit = Run(args));
sta.SetApartmentState(ApartmentState.STA);
sta.Start();
sta.Join();
return exit;

static int Run(string[] args)
{
var root = FindRepoRoot();
var outDir = Path.Combine(root, "tools", "IconGen", "out");
Directory.CreateDirectory(outDir);

var variants = Design.Variants;
var chosen = args.Length > 0 ? args[0] : "hexa"; // icône actuelle de l'outil

// Aperçus SVG de toutes les variantes (pour choisir), l'icône finale pour la variante choisie.
foreach (var v in variants)
{
    File.WriteAllText(Path.Combine(outDir, $"icone-{v}.svg"), Svg.Write(Design.Build(v, 256)));
    File.WriteAllText(Path.Combine(outDir, $"icone-{v}-16.svg"), Svg.Write(Design.Build(v, 16)));
}

// « apercu » : seulement la planche de comparaison, sans toucher à l'icône de l'outil.
// « apercu nom1,nom2… » : seulement ces variantes (et « propositions-<n°>.html » si un 3e argument donne un numéro).
if (chosen == "apercu")
{
    var shown = args.Length > 1 ? args[1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : variants;
    var unknown = shown.Where(v => !variants.Contains(v)).ToList();
    if (unknown.Count > 0) { Console.Error.WriteLine($"Variante inconnue : {string.Join(", ", unknown)}"); return 1; }
    var file = Path.Combine(outDir, args.Length > 2 ? $"propositions-{args[2]}.html" : "propositions.html");
    File.WriteAllText(file, Preview.Write(shown), new UTF8Encoding(true));
    Console.WriteLine($"Planche : {file}");
    return 0;
}
if (!variants.Contains(chosen)) { Console.Error.WriteLine($"Variante inconnue : {chosen}"); return 1; }

int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
var frames = sizes.Select(s => (Size: s, Bitmap: Render.Draw(Design.Build(chosen, s), s))).ToList();
foreach (var f in frames.Where(f => f.Size is 16 or 32 or 48 or 256))
    File.WriteAllBytes(Path.Combine(outDir, $"apercu-{f.Size}.png"), Render.Png(f.Bitmap));

var icoPath = Path.Combine(root, "src", "MkwOnline.App", "Theme", "AppIcon.ico");
File.WriteAllBytes(icoPath, Ico.Write(frames));
File.Copy(Path.Combine(outDir, $"icone-{chosen}.svg"), Path.Combine(root, "src", "MkwOnline.App", "Theme", "AppIcon.svg"), true);
// Le logo en haut à gauche de l'outil : le même dessin, en vectoriel WPF, avec le détail des petites tailles (32 px).
File.WriteAllText(Path.Combine(root, "src", "MkwOnline.App", "Theme", "AppLogo.xaml"), XamlLogo.Write(Design.Build(chosen, 32)), new UTF8Encoding(true));
Console.WriteLine($"Variante « {chosen} » : {icoPath} ({sizes.Length} tailles)");
return 0;
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MKWOnline.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("MKWOnline.slnx introuvable");
}

// ---------- Le dessin, sur une grille 256 x 256 ----------

/// <summary>Trait arrondi. Dash : tirets, en multiples de l'épaisseur (null = trait plein).</summary>
record Line(IReadOnlyList<Point> Points, double Width, Color Color, double[]? Dash = null);
record Dot(Point Center, double Radius, Color Color);
/// <summary>Le dessin complet : carré arrondi (dégradé BgA → BgB, du haut gauche au bas droite), traits, puis points.</summary>
record Shapes(double Inset, double Corner, List<Line> Lines, List<Dot> Dots, Color BgA, Color BgB, List<Poly>? Polys = null);
/// <summary>Forme pleine (triangle « lecture », croix directionnelle), coins arrondis par un contour de largeur Round.</summary>
record Poly(IReadOnlyList<Point> Points, Color Color, double Round);

static class Design
{
    public static readonly Color Light = Color.FromRgb(0x5A, 0xA4, 0xFF);   // haut gauche
    public static readonly Color Deep = Color.FromRgb(0x07, 0x4C, 0xD9);    // bas droite (proche de l'Accent #0A6CFF)
    public static readonly Color Ink = Colors.White;
    public static readonly Color Core = Color.FromRgb(0x0A, 0x6C, 0xFF);    // cœur des nœuds = Accent

    const double C = 128;

    /// <summary>Point de la spirale d'Archimède : rayon qui grandit régulièrement avec l'angle.</summary>
    static Point At(double r, double angle) => new(C + r * Math.Cos(angle), C + r * Math.Sin(angle));

    static List<Point> Spiral(double r0, double r1, double turns, double endAngle, int steps = 600)
    {
        var pts = new List<Point>(steps + 1);
        var span = turns * 2 * Math.PI;
        for (int i = 0; i <= steps; i++)
        {
            var t = (double)i / steps;
            pts.Add(At(r0 + (r1 - r0) * t, endAngle - span * (1 - t)));
        }
        return pts;
    }

    /// <summary>Nœud « serveur » : disque blanc avec un cœur bleu (plein aux petites tailles).</summary>
    static void Node(List<Dot> dots, Point p, double r, bool hollow, Color? core = null)
    {
        dots.Add(new Dot(p, r, Ink));
        if (hollow) dots.Add(new Dot(p, r * 0.42, core ?? Core));
    }

    /// <summary>Arc de cercle autour du centre, de l'angle a0 à l'angle a1 (radians).</summary>
    static List<Point> Arc(double r, double a0, double a1, int steps = 200)
        => Enumerable.Range(0, steps + 1).Select(i => At(r, a0 + (a1 - a0) * i / steps)).ToList();

    static double Deg(double d) => d * Math.PI / 180;

    // Fond sombre de la variante « nuit »
    static readonly Color NightA = Color.FromRgb(0x1E, 0x2D, 0x4A), NightB = Color.FromRgb(0x0A, 0x11, 0x1F);
    static readonly Color Glow = Color.FromRgb(0x5A, 0xA4, 0xFF);

    public static readonly string[] Variants = ["spirale", "galaxie", "paquets", "onde", "piste", "constellation", "nuit",
        "lecture", "tourbillon", "fibre", "circuit", "manette", "aurore",
        "ruban", "triangle", "hexa", "carre", "vagues", "eclair",
        "chevrons", "cable", "infini", "drapeau", "serveur", "monogramme"];

    /// <summary>Contour d'un rectangle à coins arrondis (pour les traits), dans le sens des aiguilles d'une montre.</summary>
    static List<Point> RoundRect(double x, double y, double w, double h, double r)
    {
        var pts = new List<Point>();
        void Corner(double cx, double cy, double a0)
        {
            for (int i = 0; i <= 8; i++) pts.Add(new Point(cx + r * Math.Cos(a0 + Math.PI / 2 * i / 8), cy + r * Math.Sin(a0 + Math.PI / 2 * i / 8)));
        }
        Corner(x + w - r, y + r, -Math.PI / 2);
        Corner(x + w - r, y + h - r, 0);
        Corner(x + r, y + h - r, Math.PI / 2);
        Corner(x + r, y + r, Math.PI);
        pts.Add(pts[0]);
        return pts;
    }

    /// <summary>Spirale à côtés droits (3 = triangle, 4 = carré, 6 = hexagone) : un sommet par côté, rayon qui grandit.</summary>
    static List<Point> PolySpiral(int sides, double r0, double r1, double turns, double endAngle)
    {
        var count = (int)Math.Round(turns * sides);
        return Enumerable.Range(0, count + 1)
            .Select(k => At(r0 + (r1 - r0) * k / count, endAngle - (count - k) * 2 * Math.PI / sides))
            .ToList();
    }

    /// <summary>Spirale en ruban : fine au centre, épaisse au bout, bout arrondi. Renvoie le contour à remplir.</summary>
    static List<Point> Ribbon(List<Point> centre, double w0, double w1)
    {
        var left = new List<Point>();
        var right = new List<Point>();
        for (int i = 0; i < centre.Count; i++)
        {
            var a = centre[Math.Max(i - 1, 0)];
            var b = centre[Math.Min(i + 1, centre.Count - 1)];
            var dir = b - a; dir.Normalize();
            var normal = new Vector(-dir.Y, dir.X);
            var half = (w0 + (w1 - w0) * i / (centre.Count - 1)) / 2;
            left.Add(centre[i] + normal * half);
            right.Add(centre[i] - normal * half);
        }
        // Bout arrondi : demi-tour de la gauche vers la droite, autour du dernier point.
        var last = centre[^1];
        var start = Math.Atan2(left[^1].Y - last.Y, left[^1].X - last.X);
        var cap = Enumerable.Range(1, 15)
            .Select(k => last + new Vector(Math.Cos(start - Math.PI * k / 16), Math.Sin(start - Math.PI * k / 16)) * (w1 / 2)).ToList();
        right.Reverse();
        return [.. left, .. cap, .. right];
    }

    // Fond violet → bleu de la variante « aurore »
    static readonly Color AuroraA = Color.FromRgb(0x9A, 0x6B, 0xFF), AuroraB = Color.FromRgb(0x1D, 0x4F, 0xF0);
    static readonly Color AuroraCore = Color.FromRgb(0x5B, 0x55, 0xF5);

    public static readonly Dictionary<string, string> Descriptions = new()
    {
        ["spirale"] = "La partie part de l'hôte (centre) et s'enroule jusqu'aux joueurs.",
        ["galaxie"] = "Deux bras depuis le même centre : deux PC reliés par la partie.",
        ["paquets"] = "Une spirale de points qui grossissent : les données qui circulent.",
        ["onde"] = "Des arcs qui tournent autour de l'hôte, comme un signal qui se propage.",
        ["piste"] = "La spirale devient une route avec sa ligne pointillée : on joue, on roule.",
        ["constellation"] = "Les joueurs reliés en ligne droite, sur une spirale en fond : le réseau.",
        ["nuit"] = "La spirale actuelle en bleu lumineux sur fond sombre, nœuds blancs.",
        ["lecture"] = "Le bouton « Jouer » au centre, entouré par la connexion qui s'enroule.",
        ["tourbillon"] = "Trois bras qui tournent ensemble : plusieurs joueurs aspirés dans la même partie.",
        ["fibre"] = "Trois voies parallèles qui s'enroulent : un câble, une fibre, ou les voies d'une piste.",
        ["circuit"] = "Une spirale carrée, comme les pistes d'un circuit imprimé : le côté réseau et serveur.",
        ["manette"] = "La croix directionnelle d'une manette, entourée par la spirale : jouer en ligne.",
        ["aurore"] = "La spirale actuelle sur un dégradé violet → bleu, plus vif.",
        ["ruban"] = "Un seul ruban qui s'enroule, fin au centre et épais au bout : la connexion qui prend de l'ampleur.",
        ["triangle"] = "Une spirale en triangle, pointe à droite : un bouton « Jouer » qui s'enroule.",
        ["hexa"] = "Actuelle. Une spirale en hexagone : le côté réseau, les ruches de serveurs.",
        ["carre"] = "Une spirale carrée épaisse et franche : simple, solide, lisible en tout petit.",
        ["vagues"] = "Trois ondes qui avancent ensemble : le signal qui passe entre les joueurs.",
        ["eclair"] = "Un éclair : la connexion rapide, la partie qui démarre tout de suite.",
        ["chevrons"] = "Trois flèches qui avancent, de plus en plus nettes : « on y va », la course qui démarre.",
        ["cable"] = "Un câble enroulé qui se déroule jusqu'à sa prise : brancher les joueurs ensemble.",
        ["infini"] = "Le signe infini : une boucle sans fin, comme une partie qui relie tout le monde.",
        ["drapeau"] = "Le drapeau à damier qui flotte : la course, l'arrivée, le jeu.",
        ["serveur"] = "Trois baies de serveur empilées : l'outil qui héberge la partie.",
        ["monogramme"] = "Un grand « M » d'un seul trait : MKW Online, tout simplement.",
    };

    public static Shapes Build(string variant, int px)
    {
        bool tiny = px <= 24, small = px <= 48;
        // Aux petites tailles, le carré prend toute la place et le trait s'épaissit.
        var inset = tiny ? 0 : small ? 6 : 12;
        var corner = tiny ? 60 : 56;
        var lines = new List<Line>();
        var dots = new List<Dot>();
        var end = -Math.PI / 4; // le bout de la spirale vise le coin haut droit
        Color bgA = Light, bgB = Deep;
        var polys = new List<Poly>();

        switch (variant)
        {
            case "chevrons":
            {
                int count = tiny ? 2 : 3;
                double h = tiny ? 52 : 46, d = tiny ? 48 : 38;
                var x0 = C - ((count - 1) * d + h) / 2;
                for (int k = 0; k < count; k++)
                {
                    var x = x0 + k * d;
                    var alpha = (byte)(k == count - 1 ? 255 : count == 3 && k == 0 ? 120 : 185);
                    lines.Add(new Line([new(x, C - h), new(x + h, C), new(x, C + h)], tiny ? 28 : small ? 22 : 19, Color.FromArgb(alpha, 255, 255, 255)));
                }
                break;
            }
            case "cable":
            {
                // Câble enroulé au centre, qui part en ligne droite vers le coin haut droit et finit par une prise.
                var coil = Spiral(tiny ? 12 : 8, tiny ? 46 : 50, tiny ? 1.1 : small ? 1.5 : 1.9, Deg(-45)); // la bobine finit face à la prise
                var dir = new Vector(1, -1); dir.Normalize();
                var plugBase = new Point(C + 62, C - 62);
                var path = coil.Concat([plugBase - dir * 6]).ToList();
                double w = tiny ? 22 : small ? 16 : 13;
                lines.Add(new Line(path, w, Ink));
                // La prise : un bloc plein dans l'axe du câble, et ses deux broches.
                var n = new Vector(-dir.Y, dir.X);
                double pw = tiny ? 22 : 18, pl = tiny ? 26 : 24;
                polys.Add(new Poly([plugBase + n * pw, plugBase + n * pw + dir * pl, plugBase - n * pw + dir * pl, plugBase - n * pw], Ink, tiny ? 8 : 6));
                if (!tiny)
                    foreach (var s in new[] { -1.0, 1.0 })
                        lines.Add(new Line([plugBase + dir * pl + n * (s * 8), plugBase + dir * (pl + 16) + n * (s * 8)], small ? 7 : 6, Ink));
                break;
            }
            case "infini":
            {
                double a = tiny ? 92 : 88;
                var pts = Enumerable.Range(0, 401).Select(i =>
                {
                    var t = 2 * Math.PI * i / 400;
                    var den = 1 + Math.Sin(t) * Math.Sin(t);
                    return new Point(C + a * Math.Cos(t) / den, C + a * Math.Sin(t) * Math.Cos(t) / den * 1.25);
                }).ToList();
                lines.Add(new Line(pts, tiny ? 26 : small ? 20 : 18, Ink));
                break;
            }
            case "drapeau":
            {
                // Damier qui ondule, accroché à son mât.
                int cols = tiny ? 3 : 4, rows = tiny ? 2 : 3;
                double cell = tiny ? 40 : 30, x0 = tiny ? 82 : 76, y0 = tiny ? 70 : 64;
                Point P(double x, double y) => new(x, y + (tiny ? 8 : 9) * Math.Sin((x - x0) / (cols * cell) * 2 * Math.PI));
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                        if ((r + c) % 2 == 0)
                        {
                            double x = x0 + c * cell, y = y0 + r * cell;
                            polys.Add(new Poly([P(x, y), P(x + cell, y), P(x + cell, y + cell), P(x, y + cell)], Ink, 1));
                        }
                var border = new List<Point>();
                for (int i = 0; i <= 20; i++) border.Add(P(x0 + cols * cell * i / 20, y0));
                for (int i = 20; i >= 0; i--) border.Add(P(x0 + cols * cell * i / 20, y0 + rows * cell));
                border.Add(border[0]);
                lines.Add(new Line(border, tiny ? 6 : 4, Ink));
                lines.Add(new Line([new(x0 - 6, y0 - 12), new(x0 - 6, tiny ? 212 : 206)], tiny ? 16 : 12, Ink));
                break;
            }
            case "serveur":
            {
                int racks = tiny ? 2 : 3;
                double w = tiny ? 150 : 144, h = tiny ? 52 : 40, gap = tiny ? 18 : 12;
                var total = racks * h + (racks - 1) * gap;
                for (int k = 0; k < racks; k++)
                {
                    double x = C - w / 2, y = C - total / 2 + k * (h + gap);
                    lines.Add(new Line(RoundRect(x, y, w, h, tiny ? 12 : 10), tiny ? 14 : small ? 10 : 9, Ink));
                    // Les voyants : de petits traits à droite, et une fente à gauche.
                    lines.Add(new Line([new(x + w - (tiny ? 44 : 40), y + h / 2), new(x + w - (tiny ? 22 : 22), y + h / 2)], tiny ? 12 : 9, Ink));
                    if (!tiny) lines.Add(new Line([new(x + 22, y + h / 2), new(x + 66, y + h / 2)], small ? 9 : 7, Color.FromArgb(150, 255, 255, 255)));
                }
                break;
            }
            case "monogramme":
            {
                lines.Add(new Line([new(68, 186), new(68, 74), new(128, 150), new(188, 74), new(188, 186)], tiny ? 34 : small ? 28 : 26, Ink));
                break;
            }
            case "ruban":
            {
                var centre = Spiral(tiny ? 10 : 6, tiny ? 76 : 80, tiny ? 1.4 : small ? 1.9 : 2.3, end, 900);
                polys.Add(new Poly(Ribbon(centre, tiny ? 10 : small ? 5 : 3, tiny ? 46 : small ? 38 : 34), Ink, 1));
                break;
            }
            case "triangle":
            {
                var pts = PolySpiral(3, tiny ? 20 : 10, tiny ? 96 : 96, tiny ? 1.7 : small ? 2.4 : 3.0, 0);
                // Recentre : un triangle n'est pas centré sur son sommet de départ.
                var cx = (pts.Min(q => q.X) + pts.Max(q => q.X)) / 2;
                var cy = (pts.Min(q => q.Y) + pts.Max(q => q.Y)) / 2;
                lines.Add(new Line(pts.Select(q => new Point(q.X - cx + C, q.Y - cy + C)).ToList(), tiny ? 24 : small ? 17 : 13, Ink));
                break;
            }
            case "hexa":
            {
                var pts = PolySpiral(6, tiny ? 14 : 8, tiny ? 86 : 90, tiny ? 1.5 : small ? 2.0 : 2.5, Deg(-90));
                lines.Add(new Line(pts, tiny ? 24 : small ? 17 : 13, Ink));
                break;
            }
            case "carre":
            {
                var pts = PolySpiral(4, tiny ? 16 : 10, tiny ? 104 : 108, tiny ? 1.5 : small ? 2.0 : 2.5, Deg(-45));
                var cx = (pts.Min(q => q.X) + pts.Max(q => q.X)) / 2;
                var cy = (pts.Min(q => q.Y) + pts.Max(q => q.Y)) / 2;
                lines.Add(new Line(pts.Select(q => new Point(q.X - cx + C, q.Y - cy + C)).ToList(), tiny ? 26 : small ? 20 : 17, Ink));
                break;
            }
            case "vagues":
            {
                double[] rows = tiny ? [88, 168] : [76, 128, 180];
                for (int k = 0; k < rows.Length; k++)
                {
                    var y0 = rows[k];
                    var amp = tiny ? 18 : 16;
                    var pts = Enumerable.Range(0, 121).Select(i =>
                    {
                        var x = 50 + 156.0 * i / 120;
                        return new Point(x, y0 + amp * Math.Sin((x - 50) / 156 * 2 * Math.PI * 1.25 + k * 0.9));
                    }).ToList();
                    var alpha = (byte)(rows.Length == 2 ? (k == 0 ? 255 : 190) : (k == 1 ? 255 : 185));
                    lines.Add(new Line(pts, tiny ? 24 : small ? 17 : 14, Color.FromArgb(alpha, 255, 255, 255)));
                }
                break;
            }
            case "eclair":
            {
                polys.Add(new Poly([new(150, 30), new(76, 144), new(122, 144), new(102, 226), new(182, 106), new(134, 106), new(168, 30)],
                    Ink, tiny ? 14 : 10));
                break;
            }
            case "aurore":
            {
                var day = Build("spirale", px);
                return day with { BgA = AuroraA, BgB = AuroraB, Dots = day.Dots.Select(d => d.Color == Core ? d with { Color = AuroraCore } : d).ToList() };
            }
            case "lecture":
            {
                // Triangle « Jouer » (son centre de gravité au centre), et la spirale qui l'entoure.
                double h = tiny ? 40 : small ? 34 : 30;
                polys.Add(new Poly([new(C - h * 0.75, C - h), new(C - h * 0.75, C + h), new(C + h * 1.0, C)], Ink, tiny ? 16 : 12));
                var pts = Spiral(tiny ? 66 : 60, tiny ? 92 : 90, tiny ? 0.8 : small ? 1.0 : 1.25, end);
                lines.Add(new Line(pts, tiny ? 22 : small ? 16 : 13, Ink));
                Node(dots, pts[^1], tiny ? 24 : small ? 22 : 20, !tiny);
                break;
            }
            case "tourbillon":
            {
                double w = tiny ? 22 : small ? 16 : 13;
                for (int k = 0; k < 3; k++)
                {
                    var pts = Spiral(14, tiny ? 84 : 88, tiny ? 0.6 : 0.8, end + k * Deg(120));
                    lines.Add(new Line(pts, w, Ink));
                    Node(dots, pts[^1], tiny ? 20 : small ? 18 : 16, !small);
                }
                Node(dots, new Point(C, C), tiny ? 24 : small ? 20 : 19, !small);
                break;
            }
            case "fibre":
            {
                // Trois voies parallèles : même spirale, rayons décalés, plus pâles vers l'intérieur.
                double turns = tiny ? 1.0 : small ? 1.2 : 1.4;
                double gap = tiny ? 22 : small ? 17 : 15;
                double w = tiny ? 15 : small ? 10 : 8;
                int lanes = tiny ? 2 : 3;
                for (int k = 0; k < lanes; k++)
                {
                    var off = (k - (lanes - 1) / 2.0) * gap;
                    var alpha = (byte)(k == lanes - 1 ? 255 : k == 0 ? 150 : 205);
                    lines.Add(new Line(Spiral(34 + off, 74 + off, turns, end), w, Color.FromArgb(alpha, 255, 255, 255)));
                }
                Node(dots, At(74 + (lanes - 1) / 2.0 * gap, end), tiny ? 24 : small ? 21 : 19, !tiny);
                break;
            }
            case "circuit":
            {
                // Spirale carrée qui part du centre, avec des pastilles de soudure aux deux bouts.
                double step = tiny ? 44 : small ? 34 : 26;
                int segments = tiny ? 5 : small ? 7 : 9;
                var pts = new List<Point> { new(C, C) };
                var dirs = new[] { new Vector(1, 0), new Vector(0, 1), new Vector(-1, 0), new Vector(0, -1) };
                var p = new Point(C, C);
                for (int k = 0; k < segments; k++)
                {
                    p += dirs[(k + 3) % 4] * step * ((k + 2) / 2);
                    pts.Add(p);
                }
                // Recentre le dessin dans le carré.
                var cx = (pts.Min(q => q.X) + pts.Max(q => q.X)) / 2;
                var cy = (pts.Min(q => q.Y) + pts.Max(q => q.Y)) / 2;
                pts = pts.Select(q => new Point(q.X - cx + C, q.Y - cy + C)).ToList();
                lines.Add(new Line(pts, tiny ? 24 : small ? 17 : 13, Ink));
                Node(dots, pts[0], tiny ? 22 : small ? 19 : 17, !small);
                Node(dots, pts[^1], tiny ? 26 : small ? 23 : 21, !tiny);
                if (!small) Node(dots, pts[segments / 2 + 1], 12, true);
                break;
            }
            case "manette":
            {
                // Croix directionnelle pleine au centre, la spirale autour.
                double a = tiny ? 15 : small ? 12 : 11;   // demi-largeur d'une branche
                double l = tiny ? 42 : small ? 36 : 33;   // demi-longueur d'une branche
                polys.Add(new Poly([
                    new(C - a, C - l), new(C + a, C - l), new(C + a, C - a), new(C + l, C - a), new(C + l, C + a), new(C + a, C + a),
                    new(C + a, C + l), new(C - a, C + l), new(C - a, C + a), new(C - l, C + a), new(C - l, C - a), new(C - a, C - a)], Ink, tiny ? 10 : 8));
                // Le creux au centre et les petites flèches gravées : une vraie croix de manette, pas une croix de pharmacie.
                if (!tiny)
                {
                    dots.Add(new Dot(new Point(C, C), a * 0.55, Core));
                    var tip = l - a * 0.9;
                    foreach (var (dx, dy) in new[] { (0.0, -1.0), (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0) })
                    {
                        var apex = new Point(C + dx * (tip + 4), C + dy * (tip + 4));
                        var b1 = new Point(C + dx * (tip - 4) - dy * 5, C + dy * (tip - 4) + dx * 5);
                        var b2 = new Point(C + dx * (tip - 4) + dy * 5, C + dy * (tip - 4) - dx * 5);
                        if (!small) polys.Add(new Poly([apex, b1, b2], Core, 2));
                    }
                }
                var pts = Spiral(tiny ? 64 : 58, tiny ? 92 : 90, tiny ? 0.75 : small ? 0.95 : 1.2, end);
                lines.Add(new Line(pts, tiny ? 20 : small ? 15 : 12, Ink));
                Node(dots, pts[^1], tiny ? 24 : small ? 21 : 19, !tiny);
                break;
            }
            case "nuit":
            {
                // Même dessin que « spirale », recoloré : fond nuit, trait bleu lumineux, nœuds blancs à cœur bleu.
                var day = Build("spirale", px);
                return day with
                {
                    BgA = NightA, BgB = NightB,
                    Lines = day.Lines.Select(l => l with { Color = Glow }).ToList(),
                    Dots = day.Dots.Select(d => d.Color == Core ? d with { Color = NightB } : d).ToList(),
                };
            }
            case "onde":
            {
                // Arcs autour de l'hôte, chacun décalé du précédent : un signal qui tourne en s'éloignant.
                double[] radii = tiny ? [52, 88] : small ? [46, 86] : [42, 64, 86];
                double w = tiny ? 26 : small ? 18 : 14;
                double span = Deg(tiny ? 250 : 240);
                for (int i = 0; i < radii.Length; i++)
                {
                    var a1 = end - Deg(75) * (radii.Length - 1 - i);
                    lines.Add(new Line(Arc(radii[i], a1 - span, a1), w, Ink));
                }
                Node(dots, new Point(C, C), tiny ? 26 : small ? 22 : 19, !small);
                Node(dots, At(radii[^1], end), tiny ? 28 : small ? 24 : 21, !tiny);
                break;
            }
            case "piste":
            {
                // Une route en spirale : bande blanche large, ligne centrale en pointillés bleus.
                double turns = tiny ? 1.05 : small ? 1.35 : 1.6;
                double w = tiny ? 40 : small ? 34 : 30;
                var pts = Spiral(tiny ? 26 : 22, tiny ? 80 : 84, turns, end);
                lines.Add(new Line(pts, w, Ink));
                if (!tiny) lines.Add(new Line(pts.Skip(pts.Count / 12).ToList(), small ? 6 : 5, Core, [1.8, 1.8]));
                Node(dots, pts[^1], tiny ? 28 : small ? 25 : 23, !tiny);
                break;
            }
            case "constellation":
            {
                // Spirale discrète en fond, et les joueurs reliés par des traits droits : le réseau de la partie.
                var pts = Spiral(12, tiny ? 80 : 86, tiny ? 1.5 : 2.1, end, 1200);
                if (!tiny) lines.Add(new Line(pts, small ? 9 : 7, Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));
                double[] at = tiny ? [0, 0.55, 1] : small ? [0, 0.45, 0.75, 1] : [0, 0.32, 0.56, 0.78, 1];
                var nodes = at.Select(t => t == 0 ? new Point(C, C) : pts[(int)(t * (pts.Count - 1))]).ToList();
                lines.Add(new Line(nodes, tiny ? 20 : small ? 13 : 9, Ink));
                for (int i = 0; i < nodes.Count; i++)
                {
                    var last = i == nodes.Count - 1;
                    var r = last ? (tiny ? 28 : small ? 24 : 22) : i == 0 ? (tiny ? 22 : small ? 18 : 17) : (tiny ? 16 : small ? 14 : 13);
                    Node(dots, nodes[i], r, !tiny && (last || !small));
                }
                break;
            }
            case "spirale":
            {
                double turns = tiny ? 1.5 : small ? 2.0 : 2.4;
                double w = tiny ? 30 : small ? 20 : 15;
                double rEnd = tiny ? 78 : 84;
                var pts = Spiral(tiny ? 18 : 12, rEnd, turns, end);
                lines.Add(new Line(pts, w, Ink));
                Node(dots, new Point(C, C), tiny ? 20 : small ? 17 : 17, !small);          // l'hôte, au centre
                if (!small)
                {
                    Node(dots, pts[(int)(pts.Count * 0.45)], 13, true);                     // joueurs sur le chemin
                    Node(dots, pts[(int)(pts.Count * 0.74)], 13, true);
                }
                Node(dots, pts[^1], tiny ? 30 : small ? 26 : 23, !tiny);                    // le nœud au bout
                break;
            }
            case "galaxie":
            {
                // Deux bras qui partent du même centre : deux PC reliés par la partie.
                double turns = tiny ? 0.9 : 1.15;
                double w = tiny ? 30 : small ? 20 : 16;
                foreach (var phase in new[] { 0.0, Math.PI })
                {
                    var pts = Spiral(16, tiny ? 80 : 86, turns, end + phase);
                    lines.Add(new Line(pts, w, Ink));
                    Node(dots, pts[^1], tiny ? 28 : small ? 24 : 22, !tiny);
                }
                Node(dots, new Point(C, C), tiny ? 26 : small ? 22 : 20, !small);
                break;
            }
            case "paquets":
            {
                // La spirale faite de points qui grossissent : les paquets qui circulent.
                double turns = tiny ? 1.25 : small ? 1.75 : 2.25;
                int count = tiny ? 7 : small ? 12 : 22;
                var pts = Spiral(10, tiny ? 78 : 84, turns, end, 2000);
                for (int i = 0; i < count; i++)
                {
                    var t = Math.Pow((double)i / (count - 1), 0.85);
                    var p = pts[(int)(t * (pts.Count - 1))];
                    var r = (tiny ? 10 : small ? 7 : 4.5) + t * (tiny ? 10 : small ? 9 : 8);
                    if (i == count - 1) Node(dots, p, tiny ? 28 : small ? 25 : 22, !tiny);
                    else dots.Add(new Dot(p, r, Ink));
                }
                break;
            }
        }
        return new Shapes(inset, corner, lines, dots, bgA, bgB, polys);
    }
}

// ---------- Sortie SVG ----------

static class Svg
{
    static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string Write(Shapes s)
    {
        var b = new StringBuilder();
        b.AppendLine("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">""");
        b.AppendLine($"""  <defs><linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{Hex(s.BgA)}"/><stop offset="1" stop-color="{Hex(s.BgB)}"/></linearGradient></defs>""");
        var size = 256 - 2 * s.Inset;
        b.AppendLine($"""  <rect x="{N(s.Inset)}" y="{N(s.Inset)}" width="{N(size)}" height="{N(size)}" rx="{N(s.Corner)}" fill="url(#bg)"/>""");
        foreach (var poly in s.Polys ?? [])
            b.AppendLine($"""  <path d="M{string.Join(" L", poly.Points.Select(q => $"{N(q.X)} {N(q.Y)}"))} Z" fill="{Hex(poly.Color)}" stroke="{Hex(poly.Color)}" stroke-width="{N(poly.Round)}" stroke-linejoin="round"/>""");
        foreach (var l in s.Lines)
        {
            var step = l.Points.Count > 60 ? 3 : 1; // courbes : un point sur trois suffit ; lignes brisées : tous
            var d = new StringBuilder($"M{N(l.Points[0].X)} {N(l.Points[0].Y)}");
            for (int i = step; i < l.Points.Count - 1; i += step) d.Append($"L{N(l.Points[i].X)} {N(l.Points[i].Y)}");
            d.Append($"L{N(l.Points[^1].X)} {N(l.Points[^1].Y)}");
            var opacity = l.Color.A < 255 ? $""" stroke-opacity="{N(l.Color.A / 255.0)}" """ : " ";
            var style = l.Dash is { } dash
                ? $"""stroke-dasharray="{string.Join(" ", dash.Select(x => N(x * l.Width)))}" stroke-linecap="butt" """
                : """stroke-linecap="round" """;
            b.AppendLine($"""  <path d="{d}" fill="none" stroke="{Hex(l.Color)}"{opacity}stroke-width="{N(l.Width)}" {style}stroke-linejoin="round"/>""");
        }
        foreach (var dot in s.Dots)
            b.AppendLine($"""  <circle cx="{N(dot.Center.X)}" cy="{N(dot.Center.Y)}" r="{N(dot.Radius)}" fill="{Hex(dot.Color)}"/>""");
        b.AppendLine("</svg>");
        return b.ToString();
    }
}

// ---------- Sortie XAML : DrawingImage « AppLogo » pour la barre de titre ----------

static class XamlLogo
{
    static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string Write(Shapes s)
    {
        var b = new StringBuilder();
        b.AppendLine("<!-- Généré par tools\\IconGen (ne pas modifier à la main) : le logo de l'outil, même dessin que AppIcon.ico. -->");
        b.AppendLine("""<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">""");
        b.AppendLine("""    <DrawingImage x:Key="AppLogo">""");
        b.AppendLine("""        <DrawingImage.Drawing>""");
        b.AppendLine("""            <DrawingGroup>""");
        // Cadre invisible 256 x 256 : le logo garde ses proportions et ses marges.
        b.AppendLine("""                <GeometryDrawing Brush="Transparent" Geometry="M0,0 H256 V256 H0 Z" />""");
        var size = 256 - 2 * s.Inset;
        b.AppendLine($"""                <GeometryDrawing Geometry="M{N(s.Inset + s.Corner)},{N(s.Inset)} H{N(s.Inset + size - s.Corner)} A{N(s.Corner)},{N(s.Corner)} 0 0 1 {N(s.Inset + size)},{N(s.Inset + s.Corner)} V{N(s.Inset + size - s.Corner)} A{N(s.Corner)},{N(s.Corner)} 0 0 1 {N(s.Inset + size - s.Corner)},{N(s.Inset + size)} H{N(s.Inset + s.Corner)} A{N(s.Corner)},{N(s.Corner)} 0 0 1 {N(s.Inset)},{N(s.Inset + size - s.Corner)} V{N(s.Inset + s.Corner)} A{N(s.Corner)},{N(s.Corner)} 0 0 1 {N(s.Inset + s.Corner)},{N(s.Inset)} Z">""");
        b.AppendLine($"""                    <GeometryDrawing.Brush><LinearGradientBrush StartPoint="0,0" EndPoint="1,1"><GradientStop Offset="0" Color="{Hex(s.BgA)}" /><GradientStop Offset="1" Color="{Hex(s.BgB)}" /></LinearGradientBrush></GeometryDrawing.Brush>""");
        b.AppendLine("""                </GeometryDrawing>""");
        foreach (var poly in s.Polys ?? [])
            b.AppendLine($"""                <GeometryDrawing Brush="{Hex(poly.Color)}" Geometry="M{string.Join(" L", poly.Points.Select(q => $"{N(q.X)},{N(q.Y)}"))} Z"><GeometryDrawing.Pen><Pen Brush="{Hex(poly.Color)}" Thickness="{N(poly.Round)}" LineJoin="Round" /></GeometryDrawing.Pen></GeometryDrawing>""");
        foreach (var l in s.Lines)
        {
            var step = l.Points.Count > 60 ? 3 : 1;
            var d = new StringBuilder($"M{N(l.Points[0].X)},{N(l.Points[0].Y)} L");
            for (int i = step; i < l.Points.Count - 1; i += step) d.Append($"{N(l.Points[i].X)},{N(l.Points[i].Y)} ");
            d.Append($"{N(l.Points[^1].X)},{N(l.Points[^1].Y)}");
            var pen = l.Dash is { } dash
                ? $"""<Pen Brush="{Hex(l.Color)}" Thickness="{N(l.Width)}" DashStyle="{string.Join(",", dash.Select(N))}" LineJoin="Round" />"""
                : $"""<Pen Brush="{Hex(l.Color)}" Thickness="{N(l.Width)}" StartLineCap="Round" EndLineCap="Round" LineJoin="Round" />""";
            b.AppendLine($"""                <GeometryDrawing Geometry="{d}"><GeometryDrawing.Pen>{pen}</GeometryDrawing.Pen></GeometryDrawing>""");
        }
        foreach (var dot in s.Dots)
            b.AppendLine($"""                <GeometryDrawing Brush="{Hex(dot.Color)}"><GeometryDrawing.Geometry><EllipseGeometry Center="{N(dot.Center.X)},{N(dot.Center.Y)}" RadiusX="{N(dot.Radius)}" RadiusY="{N(dot.Radius)}" /></GeometryDrawing.Geometry></GeometryDrawing>""");
        b.AppendLine("""            </DrawingGroup>""");
        b.AppendLine("""        </DrawingImage.Drawing>""");
        b.AppendLine("""    </DrawingImage>""");
        b.AppendLine("""</ResourceDictionary>""");
        return b.ToString();
    }
}

// ---------- Planche de comparaison : chaque variante rendue par WPF, comme dans l'icône ----------

static class Preview
{
    static string Img(string v, int px, int show) =>
        $"""<img src="data:image/png;base64,{Convert.ToBase64String(Render.Png(Render.Draw(Design.Build(v, px), px)))}" width="{show}" height="{show}" alt="">""";

    public static string Write(string[] variants)
    {
        var b = new StringBuilder();
        b.AppendLine("""
            <!doctype html><html lang="fr"><head><meta charset="utf-8"><title>MKW Online : propositions d'icône</title>
            <style>
            body{margin:0;padding:28px;font-family:Inter,"Segoe UI",sans-serif;background:#f3f4f6;color:#111}
            h1{font-size:22px;margin:0 0 4px}.sub{color:#555;margin:0 0 22px;font-size:14px}
            .grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(330px,1fr));gap:18px}
            .card{background:#fff;border-radius:16px;padding:18px;box-shadow:0 1px 3px #0002}
            .card h2{font-size:17px;margin:0 0 4px;display:flex;gap:8px;align-items:center}
            .tag{font-size:11px;font-weight:700;background:#e7f0ff;color:#0a6cff;border-radius:8px;padding:2px 8px}
            .card p{font-size:13px;color:#555;margin:0 0 14px;min-height:34px}
            .big{display:flex;gap:16px;align-items:center}
            .sizes{display:flex;gap:12px;align-items:flex-end}
            .sizes div{text-align:center;font-size:11px;color:#888}.sizes img{display:block;margin:0 auto 4px}
            .bars{display:flex;gap:10px;margin-top:14px}
            .bar{flex:1;border-radius:10px;padding:8px 10px;display:flex;align-items:center;gap:8px;font-size:12px;font-weight:600}
            .bar.l{background:#e9ecf1;color:#222}.bar.d{background:#1c1f24;color:#eee}
            img{image-rendering:auto}
            </style></head><body>
            <h1>MKW Online : propositions d'icône</h1>
            <p class="sub">Chaque icône est dessinée par le même outil que l'exe : en grand, puis aux vraies tailles de Windows (48, 32, 24, 16 px), et dans une barre de titre claire et sombre.</p>
            <div class="grid">
            """);
        foreach (var v in variants)
        {
            var tag = v == "hexa" ? """<span class="tag">actuelle</span>""" : "";
            b.AppendLine($"""<div class="card"><h2>{v}{tag}</h2><p>{Design.Descriptions[v]}</p><div class="big">{Img(v, 256, 128)}<div class="sizes">""");
            foreach (var s in new[] { 48, 32, 24, 16 }) b.AppendLine($"""<div>{Img(v, s, s)}{s}</div>""");
            b.AppendLine("</div></div>");
            b.AppendLine($"""<div class="bars"><div class="bar l">{Img(v, 24, 20)}MKW Online</div><div class="bar d">{Img(v, 24, 20)}MKW Online</div></div></div>""");
        }
        b.AppendLine("</div></body></html>");
        return b.ToString();
    }
}

// ---------- Rendu WPF (même dessin, à la taille voulue) ----------

static class Render
{
    public static BitmapSource Draw(Shapes s, int px)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Unspecified);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 256.0, px / 256.0));
            var size = 256 - 2 * s.Inset;
            var bg = new LinearGradientBrush(s.BgA, s.BgB, new Point(0, 0), new Point(1, 1));
            dc.DrawRoundedRectangle(bg, null, new Rect(s.Inset, s.Inset, size, size), s.Corner, s.Corner);
            foreach (var poly in s.Polys ?? [])
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(poly.Points[0], true, true);
                    ctx.PolyLineTo(poly.Points.Skip(1).ToList(), true, true);
                }
                var brush = new SolidColorBrush(poly.Color);
                dc.DrawGeometry(brush, new Pen(brush, poly.Round) { LineJoin = PenLineJoin.Round }, g);
            }
            foreach (var l in s.Lines)
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(l.Points[0], false, false);
                    ctx.PolyLineTo(l.Points.Skip(1).ToList(), true, true);
                }
                var pen = new Pen(new SolidColorBrush(l.Color), l.Width) { LineJoin = PenLineJoin.Round };
                if (l.Dash is { } dash) pen.DashStyle = new DashStyle(dash, 0);
                else { pen.StartLineCap = PenLineCap.Round; pen.EndLineCap = PenLineCap.Round; }
                dc.DrawGeometry(null, pen, g);
            }
            foreach (var d in s.Dots)
                dc.DrawEllipse(new SolidColorBrush(d.Color), null, d.Center, d.Radius, d.Radius);
        }
        var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    public static byte[] Png(BitmapSource b)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Pixels BGRA non prémultipliés, de haut en bas.</summary>
    public static byte[] Bgra(BitmapSource b)
    {
        var conv = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var stride = b.PixelWidth * 4;
        var data = new byte[stride * b.PixelHeight];
        conv.CopyPixels(data, stride, 0);
        return data;
    }
}

// ---------- Fichier .ico : BMP 32 bits jusqu'à 128 px, PNG pour 256 px (format lu par tout Windows) ----------

static class Ico
{
    public static byte[] Write(List<(int Size, BitmapSource Bitmap)> frames)
    {
        var images = frames.Select(f => f.Size >= 256 ? Render.Png(f.Bitmap) : Dib(f.Bitmap)).ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)frames.Count);
        var offset = 6 + 16 * frames.Count;
        for (int i = 0; i < frames.Count; i++)
        {
            var s = frames[i].Size;
            w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(images[i].Length); w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) w.Write(img);
        return ms.ToArray();
    }

    static byte[] Dib(BitmapSource b)
    {
        int s = b.PixelWidth;
        var px = Render.Bgra(b);
        var maskStride = ((s + 31) / 32) * 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(40); w.Write(s); w.Write(s * 2); w.Write((ushort)1); w.Write((ushort)32);
        w.Write(0); w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int y = s - 1; y >= 0; y--) w.Write(px, y * s * 4, s * 4);   // de bas en haut
        for (int y = s - 1; y >= 0; y--)
        {
            var row = new byte[maskStride];
            for (int x = 0; x < s; x++)
                if (px[(y * s + x) * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
            w.Write(row);
        }
        return ms.ToArray();
    }
}
