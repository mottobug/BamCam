namespace GeoffRoy.Voronoi;

/// <summary>
/// The plugin's own texts (menu, prompts, messages) in English and German. The fields of the Voronoi window are
/// translated by BamCam from lang/de.json.
/// </summary>
internal sealed class Texts(bool german)
{
    public bool German => german;

    public string Header => german ? "_Voronoi-Muster..." : "_Voronoi Pattern...";

    public string Description => german
        ? "Füllt eine geschlossene Form (Rechteck, Kreis, Polylinie, Spline, Region – ohne ihre Löcher) mit einem Voronoi-Muster aus einem Raster oder einer Punktliste."
        : "Fills a closed shape (rectangle, circle, polyline, spline, region – without its holes) with a Voronoi pattern from a grid or a point list.";

    public string Title => german ? "Voronoi-Muster" : "Voronoi Pattern";

    public string Undo => german ? "Voronoi-Muster erzeugen" : "Create Voronoi pattern";

    public string NoShape => german
        ? "Voronoi: Wählen Sie eine geschlossene Form (Rechteck, Kreis, geschlossene Polylinie, geschlossener Spline oder Region) und bei Bedarf eine Punktliste."
        : "Voronoi: select one closed shape (rectangle, circle, closed polyline, closed spline or region) and, if needed, a point list.";

    public string TooManyShapes(int count) => german
        ? $"Voronoi: Wählen Sie nur eine geschlossene Form; ausgewählt sind {count}."
        : $"Voronoi: select only one closed shape; {count} are selected.";

    public string IgnoredObjects(int count) => german
        ? $"Voronoi: {count} ausgewählte Objekte sind weder eine geschlossene Form noch eine Punktliste und werden nicht verwendet."
        : $"Voronoi: {count} selected objects are neither a closed shape nor a point list and are not used.";

    public string NoUserPoints => german
        ? "Voronoi: Für den Rastertyp „Eigene Punkte“ muss eine Punktliste mit ausgewählt sein."
        : "Voronoi: the grid type 'User Defined Points' needs a selected point list.";

    public string PointsNotUsed => german
        ? "Voronoi: Die ausgewählte Punktliste wird nicht verwendet, da der Rastertyp nicht „Eigene Punkte“ ist."
        : "Voronoi: the selected point list is not used because the grid type is not 'User Defined Points'.";

    public string BadSpacing => german
        ? "Voronoi: Der Abstand muss größer als 0 sein."
        : "Voronoi: the spacing must be greater than 0.";

    public string BadPerturbation => german
        ? "Voronoi: Der Zufallsversatz muss zwischen 0 und 1 liegen."
        : "Voronoi: the perturbation must be between 0 and 1.";

    public string BadThickness => german
        ? "Voronoi: Die Stegbreite darf nicht negativ sein."
        : "Voronoi: the border thickness must not be negative.";

    public string BadMinimumSize => german
        ? "Voronoi: Die Mindestgröße darf nicht negativ sein."
        : "Voronoi: the minimum size must not be negative.";

    public string MinimumSizeUnused => german
        ? "Voronoi: Die Mindestgröße wird nur mit einer Stegbreite größer als 0 verwendet."
        : "Voronoi: the minimum size is only used with a border thickness greater than 0.";

    public string TooManySeeds(int max) => german
        ? $"Voronoi: Das wären mehr als {max} Punkte. Vergrößern Sie den Abstand."
        : $"Voronoi: that would be more than {max} points. Increase the spacing.";

    public string NoSeeds => german
        ? "Voronoi: Es gibt keine Punkte im Bereich der Form."
        : "Voronoi: there are no points in the area of the shape.";

    public string Working(int seeds) => german
        ? $"Voronoi: Berechne die Zellen von {seeds} Punkten..."
        : $"Voronoi: computing the cells of {seeds} points...";

    public string NothingMade => german
        ? "Voronoi: Es ist keine Zelle entstanden (ist die Stegbreite oder die Mindestgröße zu groß?)."
        : "Voronoi: no cell was made (is the border thickness or the minimum size too large?).";

    public string Done(int cells, int seeds, string layer) => german
        ? $"Voronoi: {cells} Zellen aus {seeds} Punkten auf Ebene {layer} erzeugt."
        : $"Voronoi: {cells} cells from {seeds} points created on layer {layer}.";

    public string Dropped(int count, double minimum) => german
        ? $"Voronoi: {count} Zellen schmaler als die Mindestgröße {minimum:0.###} wurden weggelassen."
        : $"Voronoi: {count} cells narrower than the minimum size {minimum:0.###} were left out.";

    public string SeedUsed(int seed) => german
        ? $"Voronoi: Zufallszahl {seed} (unter „Zufallsstartwert“ eintragen, um dieses Muster zu wiederholen)."
        : $"Voronoi: random seed {seed} (enter it as 'Random Seed' to repeat this pattern).";

    public string Failed(string message) => german
        ? $"Voronoi: Fehler: {message}"
        : $"Voronoi: error: {message}";
}
