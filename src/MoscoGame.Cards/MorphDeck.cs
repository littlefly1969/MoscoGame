using System.Globalization;
using System.Text;

namespace MoscoGame.Cards;

internal static class MorphDeck
{
    internal static IEnumerable<(string Answer, string[] Variants, List<string> Frames)> Scenes()
    {
        const int Ink = 0x22334b;
        const int Chalk = 0xfcf1dc;
        const int Gold = 0xf0af45;
        const int Orange = 0xe57240;
        const int Rose = 0xe86788;
        const int Mint = 0x66c7a6;
        const int Sky = 0x75bbed;

        yield return ("Gufo", ["un gufo", "civetta", "una civetta"], Frames(
            Oval(160, 143, 76, 80, 0x9a6447),
            Triangle(116, 95, 98, 54, 140, 80, 0x9a6447),
            Triangle(204, 95, 222, 54, 180, 80, 0x9a6447),
            Oval(160, 166, 52, 48, 0xc98d55),
            Oval(128, 120, 27, 28, Chalk), Oval(192, 120, 27, 28, Chalk),
            Oval(128, 123, 10, 13, Ink), Oval(192, 123, 10, 13, Ink),
            Triangle(149, 140, 171, 140, 160, 158, Gold),
            Oval(135, 217, 14, 7, Gold), Oval(185, 217, 14, 7, Gold)));

        yield return ("Rana", ["una rana", "ranocchio", "un ranocchio"], Frames(
            Oval(160, 157, 69, 61, 0x4ca773),
            Oval(108, 186, 30, 21, 0x4ca773), Oval(212, 186, 30, 21, 0x4ca773),
            Oval(160, 171, 54, 37, Mint),
            Oval(120, 105, 26, 29, 0x4ca773), Oval(200, 105, 26, 29, 0x4ca773),
            Oval(120, 103, 17, 18, Chalk), Oval(200, 103, 17, 18, Chalk),
            Oval(120, 104, 7, 11, Ink), Oval(200, 104, 7, 11, Ink),
            Oval(160, 151, 34, 6, 0x316358),
            Oval(120, 201, 22, 8, 0x347e58), Oval(200, 201, 22, 8, 0x347e58)));

        yield return ("Robot", ["un robot", "robot giocattolo"], Frames(
            Box(160, 145, 134, 112, 16, Sky),
            Box(160, 71, 8, 48, 3, 0x4d83a4),
            Oval(160, 46, 13, 13, Gold),
            Box(83, 145, 22, 43, 7, 0x4d83a4), Box(237, 145, 22, 43, 7, 0x4d83a4),
            Box(160, 135, 109, 43, 11, Ink),
            Oval(127, 134, 10, 12, Mint), Oval(193, 134, 10, 12, Mint),
            Box(160, 174, 56, 14, 5, Chalk),
            Box(147, 174, 3, 14, 1, 0x4d83a4), Box(160, 174, 3, 14, 1, 0x4d83a4),
            Box(173, 174, 3, 14, 1, 0x4d83a4)));

        yield return ("Volpe", ["una volpe", "volpe rossa"], Frames(
            Oval(191, 170, 64, 31, Orange, -28), Oval(232, 153, 24, 21, Chalk, -28),
            Triangle(104, 116, 100, 54, 148, 97, Orange),
            Triangle(216, 116, 220, 54, 172, 97, Orange),
            Triangle(114, 94, 109, 68, 130, 89, Rose),
            Triangle(206, 94, 211, 68, 190, 89, Rose),
            Oval(160, 133, 61, 46, Orange),
            Oval(133, 155, 32, 19, Chalk, 30), Oval(187, 155, 32, 19, Chalk, -30),
            Oval(130, 126, 6, 8, Ink), Oval(190, 126, 6, 8, Ink),
            Oval(160, 170, 12, 8, Ink)));

        yield return ("Farfalla", ["una farfalla"], Frames(
            Oval(114, 111, 53, 38, Rose, 47), Oval(206, 111, 53, 38, Rose, -47),
            Oval(119, 170, 43, 28, Orange, -36), Oval(201, 170, 43, 28, Orange, 36),
            Oval(99, 99, 13, 18, Chalk, -35), Oval(221, 99, 13, 18, Chalk, 35),
            Oval(110, 169, 11, 12, Gold), Oval(210, 169, 11, 12, Gold),
            Oval(160, 143, 8, 48, Ink),
            Oval(149, 86, 2, 20, Ink, -34), Oval(171, 86, 2, 20, Ink, 34),
            Oval(139, 70, 5, 5, Ink), Oval(181, 70, 5, 5, Ink)));

        yield return ("Pesce", ["un pesce", "pesciolino"], Frames(
            Triangle(208, 137, 266, 91, 266, 183, Orange),
            Triangle(116, 109, 155, 74, 190, 108, Sky),
            Oval(154, 138, 72, 43, 0x389eae),
            Oval(161, 166, 48, 13, Mint),
            Oval(115, 129, 16, 17, Chalk), Oval(113, 130, 8, 9, Ink),
            Oval(168, 139, 23, 12, Sky, -35),
            Oval(79, 148, 7, 4, Ink),
            Oval(49, 126, 8, 8, Sky), Oval(56, 106, 5, 5, Mint), Oval(40, 89, 11, 11, Sky)));

        yield return ("Ape", ["un'ape", "ape operaia"], Frames(
            Oval(141, 91, 22, 35, Chalk, -35), Oval(180, 93, 22, 35, Chalk, 35),
            Triangle(219, 148, 248, 145, 221, 160, Ink),
            Oval(175, 149, 57, 34, Gold),
            Oval(186, 149, 7, 32, Ink, -9), Oval(208, 149, 6, 27, Ink, -9),
            Oval(129, 145, 30, 29, Gold),
            Oval(114, 139, 6, 8, Ink), Oval(132, 139, 6, 8, Ink),
            Oval(122, 159, 8, 3, Ink),
            Oval(119, 112, 2, 13, Ink, -31), Oval(139, 112, 2, 13, Ink, 24),
            Oval(112, 101, 5, 5, Ink), Oval(144, 101, 5, 5, Ink)));

        yield return ("Razzo", ["un razzo", "navicella", "navicella spaziale"], Frames(
            Oval(160, 183, 15, 44, Orange),
            Oval(160, 185, 8, 28, Gold),
            Triangle(135, 130, 101, 182, 149, 168, Orange),
            Triangle(185, 130, 219, 182, 171, 168, Orange),
            Box(160, 111, 64, 103, 22, Chalk),
            Triangle(128, 86, 160, 38, 192, 86, Orange),
            Box(160, 161, 59, 12, 3, 0x4d83a4),
            Oval(160, 113, 20, 20, 0x4d83a4),
            Oval(160, 113, 15, 15, Sky), Oval(155, 108, 5, 5, Chalk),
            Oval(90, 196, 8, 8, Sky), Oval(239, 97, 5, 5, Chalk)));
    }

    private delegate void Paint(StringBuilder svg, double step);

    private static List<string> Frames(params Paint[] shapes)
    {
        const int count = 10;
        var frames = new List<string>(count);
        for (var index = 0; index < count; index++)
        {
            var step = index / (double)(count - 1);
            step = step * step * (3 - 2 * step);
            var svg = new StringBuilder("""
                <svg xmlns="http://www.w3.org/2000/svg" width="640" height="520" viewBox="0 0 320 260">
                <rect width="320" height="260" rx="26" fill="#19273b"/>
                <circle cx="160" cy="128" r="115" fill="#213149"/>
                """);
            svg.Append(CultureInfo.InvariantCulture, $"""
                <g opacity="{1 - step:F3}" fill="#b9c9d3">
                <ellipse cx="160" cy="128" rx="{56 - 35 * step:F2}" ry="{72 - 55 * step:F2}"/>
                <g fill="#28374b">
                <ellipse cx="138" cy="117" rx="7" ry="10"/>
                <ellipse cx="182" cy="117" rx="7" ry="10"/>
                <rect x="144" y="156" width="32" height="4" rx="2"/>
                </g></g><g opacity="{step:F3}">
                """);

            foreach (var shape in shapes)
                shape(svg, step);

            svg.Append("</g></svg>");
            frames.Add("data:image/svg+xml;base64," +
                Convert.ToBase64String(Encoding.UTF8.GetBytes(svg.ToString())));
        }

        return frames;
    }

    private static Paint Oval(double x, double y, double rx, double ry, int color, double tilt = 0) =>
        (svg, step) =>
        {
            var cx = X(x, step);
            var cy = Y(y, step);
            svg.Append(CultureInfo.InvariantCulture,
                $"""<ellipse cx="{cx:F2}" cy="{cy:F2}" rx="{rx * step:F2}" ry="{ry * step:F2}" fill="#{color:X6}" transform="rotate({tilt * step:F2} {cx:F2} {cy:F2})"/>""");
        };

    private static Paint Box(double x, double y, double width, double height, double radius, int color) =>
        (svg, step) => svg.Append(CultureInfo.InvariantCulture,
            $"""<rect x="{X(x - width / 2, step):F2}" y="{Y(y - height / 2, step):F2}" width="{width * step:F2}" height="{height * step:F2}" rx="{radius * step:F2}" fill="#{color:X6}"/>""");

    private static Paint Triangle(double x1, double y1, double x2, double y2, double x3, double y3, int color) =>
        (svg, step) => svg.Append(CultureInfo.InvariantCulture,
            $"""<polygon points="{X(x1, step):F2},{Y(y1, step):F2} {X(x2, step):F2},{Y(y2, step):F2} {X(x3, step):F2},{Y(y3, step):F2}" fill="#{color:X6}"/>""");

    private static double X(double value, double step) => 160 + (value - 160) * step;
    private static double Y(double value, double step) => 128 + (value - 128) * step;
}
