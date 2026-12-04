using OpenCvSharp;
using TrafficCounter.Core.Geometry;
using TrafficCounter.Counting;
using TrafficCounter.Pipeline;
using TrafficCounter.Vision;

namespace TrafficCounter.Calibrator;

/// <summary>Interactive editing of the site geometry with mouse clicks on a still image.</summary>
/// <param name="modelAspect">Width/height of the detector input (e.g. 640x192 = 3.3), to show how well the band fits.</param>
/// <param name="followCamera">Let the camera model follow a turned camera when saving (ADR-0070).</param>
internal sealed class CalibrationSession(Mat image, SiteOptions site, string outputPath, double? modelAspect = null, bool followCamera = true)
{
    /// <summary>Image movement (pixels) below which the camera model is left as it is.</summary>
    private const double FollowFromPixels = 0.5;

    private const string WindowName = "TrafficCounter calibrator";
    private const int DisplayWidth = 1280;

    private enum Mode
    {
        None,
        Band,
        Sides,
        Line,
        Kerbs,
        Zone,
        Ignore,
    }

    private readonly List<Point2f> _clicks = [];
    private readonly double _scale = Math.Min(1.0, (double)DisplayWidth / image.Width);
    private MouseCallback? _callback; // keep the delegate alive while OpenCV holds it
    private Mode _mode = Mode.None;
    private bool _dirty;
    private bool _followCamera = followCamera;
    private bool _cameraChecked;
    private CameraRefit? _follow;
    private string _status = "Choose a mode: b band, w band sides, l line, k kerbs, z zone, i ignore zone";

    public void Run()
    {
        Cv2.NamedWindow(WindowName, WindowFlags.AutoSize);
        _callback = OnMouse;
        Cv2.SetMouseCallback(WindowName, _callback);

        while (true)
        {
            using Mat display = Render();
            Cv2.ImShow(WindowName, display);
            int key = Cv2.WaitKey(30);
            if (key == -1)
            {
                if (Cv2.GetWindowProperty(WindowName, WindowPropertyFlags.Visible) < 1)
                {
                    break;
                }

                continue;
            }

            switch (key)
            {
                case 'b':
                    Start(Mode.Band, "Band: click the upper edge, then the lower edge (include vehicle roofs on the far lane)");
                    break;
                case 'w':
                    Start(Mode.Sides, "Band sides: click the left edge, then the right edge (leave room beside the line); W = full width");
                    break;
                case 'W':
                    site.BandLeft = 0;
                    site.BandRight = 1;
                    _dirty = true;
                    _status = "Band over the full width";
                    break;
                case 'l':
                    Start(Mode.Line, "Line: click the start at the far property line (top), then the end at the near one (bottom)");
                    break;
                case 'k':
                    Start(Mode.Kerbs, "Kerbs: click the far kerb, then the near kerb, close to the counting line");
                    break;
                case 'z':
                    Start(Mode.Zone, "Static zone: click two opposite corners of a facade, pole or kerb away from the road");
                    break;
                case 'i':
                    Start(Mode.Ignore, "Ignore zone: click two corners around where parked vehicles stand (wheels), off the road");
                    break;
                case 'u':
                    site.IgnoreZones.Clear();
                    _dirty = true;
                    _status = "Ignore zones cleared";
                    break;
                case 'c':
                    _followCamera = !_followCamera;
                    _status = site.Camera is null
                        ? "No camera model in the configuration"
                        : _followCamera ? $"Camera model follows on save: {CameraStatus()}" : "Camera model stays as it is on save";
                    break;
                case 'x':
                    site.StaticZones.Clear();
                    _dirty = true;
                    _status = "Static zones cleared";
                    break;
                case 's':
                    site.Validate();
                    string? camera = FollowCamera(); // before the drift reference is renewed: it is what the model belongs to
                    SiteConfigurationFile.WriteGeometry(outputPath, site);
                    SaveDriftReference();
                    _dirty = false;
                    Console.WriteLine(_status);
                    if (camera is not null)
                    {
                        Console.WriteLine(camera);
                        _status = $"{_status}; {camera}";
                    }

                    break;
                case 'q' or 27:
                    if (_dirty)
                    {
                        Console.WriteLine("Unsaved changes were discarded.");
                    }

                    Cv2.DestroyAllWindows();
                    return;
            }
        }

        Cv2.DestroyAllWindows();
    }

    /// <summary>
    /// Stores ORB features of the static zones as reference for the drift check (ADR-0019) – no image.
    /// Only meaningful if the calibration image comes from the counting camera itself.
    /// </summary>
    private void SaveDriftReference()
    {
        string path = DriftReference.PathFor(outputPath);
        if (site.StaticZones.Count == 0)
        {
            _status = $"Saved to {outputPath} (no static zones, no drift reference)";
            return;
        }

        Size size = image.Size();
        DriftReference reference = DriftMonitor.CreateReference(image, site.StaticZones.Select(z => ToRect(z, size)));
        reference.Save(path);
        _status = $"Saved to {outputPath}, drift reference with {reference.Points.Count} features";
    }

    /// <summary>
    /// Renews only the drift reference from the saved static zones (no window, geometry unchanged). The camera model
    /// follows first, if there is one.
    /// </summary>
    public string RenewDriftReference()
    {
        string? camera = FollowCamera();
        SaveDriftReference();
        return camera is null ? _status : $"{_status}{Environment.NewLine}{camera}";
    }

    /// <summary>How far the camera has turned since the drift reference was made; changes nothing.</summary>
    public string CameraStatus()
    {
        if (site.Camera is null)
        {
            return "no camera model in the configuration";
        }

        if (Follow() is not { } refit)
        {
            return "no drift reference to compare with";
        }

        return refit.Succeeded ? $"{CameraFollower.Describe(refit)}; {SpeedError(refit)}" : CameraFollower.Describe(refit);
    }

    /// <summary>What the turn does to speeds if the model does not follow, in the middle of each lane.</summary>
    private string SpeedError(CameraRefit refit)
    {
        CameraModel old = site.Camera!.Model.ForFrame(image.Width, image.Height);
        double width = 5.5; // meters, if no kerbs are set
        if (site.NearKerb is float near)
        {
            LineSegment line = site.Line(image.Size());
            Point2 kerb = line.Start + ((line.End - line.Start) * near);
            width = old.ToRoad(kerb.X, kerb.Y).Across;
        }

        return FormattableString.Invariant(
            $"speeds without following: far lane {CameraFollower.SpeedErrorPercent(old, refit.Model!, width / 4):+0.0;-0.0} %, near lane {CameraFollower.SpeedErrorPercent(old, refit.Model!, width * 3 / 4):+0.0;-0.0} %");
    }

    /// <summary>The comparison of the image with the drift reference on disk, made once.</summary>
    private CameraRefit? Follow()
    {
        if (!_cameraChecked)
        {
            _follow = CameraFollower.Follow(site, image, DriftReference.Load(DriftReference.PathFor(outputPath)));
            _cameraChecked = true;
        }

        return _follow;
    }

    /// <summary>The camera model as it will be saved: turned with the camera if that is on and possible.</summary>
    private CameraModel? CameraForDisplay(Size size)
    {
        if (site.Camera is null || Math.Abs(((double)size.Width / size.Height) - (site.Camera.ReferenceWidth / site.Camera.ReferenceHeight)) > 0.01)
        {
            return null;
        }

        CameraModel model = _followCamera && Follow() is { Succeeded: true, RmsBefore: >= FollowFromPixels } refit
            ? refit.Model!
            : site.Camera.Model;
        return model.ForFrame(size.Width, size.Height);
    }

    /// <summary>
    /// Turns the camera model with the camera and writes it (ADR-0070). Keeps a copy of the configuration, and of the
    /// drift reference if the model could not follow, so that nothing is lost. Null if there is nothing to say.
    /// </summary>
    private string? FollowCamera()
    {
        if (site.Camera is null || !_followCamera || Follow() is not { } refit)
        {
            return null;
        }

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        string result;
        if (!refit.Succeeded)
        {
            string referencePath = DriftReference.PathFor(outputPath);
            File.Copy(referencePath, $"{referencePath}.bak-{stamp}", overwrite: true);
            result = $"WARNING: camera model {CameraFollower.Describe(refit)}. Check the road overlay; "
                + $"the old drift reference is kept as {Path.GetFileName(referencePath)}.bak-{stamp}";
        }
        else if (refit.RmsBefore < FollowFromPixels)
        {
            result = $"Camera model unchanged: {CameraFollower.Describe(refit)}";
        }
        else
        {
            File.Copy(outputPath, $"{outputPath}.bak-{stamp}", overwrite: true);
            CameraFollower.Apply(site, refit);
            SiteConfigurationFile.WriteCameraRotation(outputPath, site.Camera.Rotation);
            result = $"Camera model followed: {CameraFollower.Describe(refit)}; previous configuration in {Path.GetFileName(outputPath)}.bak-{stamp}";
        }

        // The reference is renewed next; from then on image and model belong together again.
        _follow = null;
        _cameraChecked = true;
        return result;
    }

    private void Start(Mode mode, string status)
    {
        _mode = mode;
        _clicks.Clear();
        _status = status;
    }

    private void OnMouse(MouseEventTypes @event, int x, int y, MouseEventFlags flags, IntPtr userData)
    {
        if (@event != MouseEventTypes.LButtonDown || _mode == Mode.None)
        {
            return;
        }

        // Store clicks as fractions of the image size.
        _clicks.Add(new Point2f((float)(x / _scale / image.Width), (float)(y / _scale / image.Height)));
        if (_clicks.Count < 2)
        {
            return;
        }

        Point2f a = _clicks[0];
        Point2f b = _clicks[1];
        switch (_mode)
        {
            case Mode.Band:
                site.BandTop = Math.Min(a.Y, b.Y);
                site.BandBottom = Math.Max(a.Y, b.Y);
                break;
            case Mode.Sides:
                site.BandLeft = Math.Min(a.X, b.X);
                site.BandRight = Math.Max(a.X, b.X);
                break;
            case Mode.Line:
                site.LineStart = new RelativePoint { X = a.X, Y = a.Y };
                site.LineEnd = new RelativePoint { X = b.X, Y = b.Y };
                break;
            case Mode.Kerbs:
                LineSegment line = site.Line(new Size(1, 1));
                site.FarKerb = Math.Clamp(line.Project(new Point2(a.X, a.Y)), 0, 1);
                site.NearKerb = Math.Clamp(line.Project(new Point2(b.X, b.Y)), 0, 1);
                break;
            case Mode.Zone:
                site.StaticZones.Add(Rectangle(a, b));
                break;
            case Mode.Ignore:
                if (!TryAddIgnoreZone(Rectangle(a, b)))
                {
                    _mode = Mode.None;
                    _clicks.Clear();
                    return;
                }

                break;
        }

        _dirty = true;
        _status = _mode == Mode.Ignore && _status.StartsWith("Warning", StringComparison.Ordinal)
            ? _status
            : _mode is Mode.Sides or Mode.Line && site.BandRoomWarning() is { } warning
                ? $"Warning: {warning}"
                : $"{_mode} set – s to save, or choose another mode";
        _mode = Mode.None;
        _clicks.Clear();
    }

    private static RelativeRect Rectangle(Point2f a, Point2f b) => new()
    {
        X = Math.Min(a.X, b.X),
        Y = Math.Min(a.Y, b.Y),
        Width = Math.Abs(a.X - b.X),
        Height = Math.Abs(a.Y - b.Y),
    };

    /// <summary>Rejects zones on the carriageway, warns about zones reaching into the sidewalks (cyclists).</summary>
    private bool TryAddIgnoreZone(RelativeRect zone)
    {
        if (site.CarriagewayRows is { } road && zone.OverlapsRows(road.Top, road.Bottom))
        {
            _status = "Rejected: an ignore zone must not overlap the carriageway between the kerbs";
            return false;
        }

        site.IgnoreZones.Add(zone);
        (float top, float bottom) = site.LineRows;
        _status = zone.OverlapsRows(top, bottom)
            ? "Warning: the zone reaches into a sidewalk row - cyclists there would be ignored. s to save, u to clear"
            : _status;
        return true;
    }

    /// <summary>Writes the current geometry drawn onto the image, without interaction (for checking a configuration).</summary>
    public void RenderTo(string path)
    {
        _followCamera = false; // show what is saved, not what a save would write
        _status = $"Configuration {Path.GetFileName(outputPath)}";
        using Mat display = Render();
        Cv2.ImWrite(path, display);
    }

    private Mat Render()
    {
        Mat display = new();
        Cv2.Resize(image, display, new Size(0, 0), _scale, _scale, InterpolationFlags.Area);
        Size size = display.Size();

        Cv2.Rectangle(display, site.BandRect(size), new Scalar(255, 200, 0), 2);
        foreach (RelativeRect zone in site.StaticZones)
        {
            Cv2.Rectangle(display, ToRect(zone, size), new Scalar(200, 0, 255), 2);
        }

        foreach (RelativeRect zone in site.IgnoreZones)
        {
            Rect rect = ToRect(zone, size);
            Cv2.Rectangle(display, rect, new Scalar(128, 128, 128), 2);
            Label(display, "ignore", rect.TopLeft + new Point(4, 20));
        }

        LineSegment line = site.Line(size);
        DrawRoadModel(display, line);
        Cv2.Line(display, ToPoint(line.Start), ToPoint(line.End), new Scalar(0, 220, 255), 3);
        DrawDirectionHint(display, line);
        foreach ((float? position, string label) in new[] { (site.FarKerb, "far kerb"), (site.NearKerb, "near kerb") })
        {
            if (position is float p)
            {
                Point2 point = line.Start + ((line.End - line.Start) * p);
                Cv2.Line(display, ToPoint(point) + new Point(-15, 0), ToPoint(point) + new Point(15, 0), new Scalar(0, 255, 0), 3);
                Label(display, label, ToPoint(point) + new Point(20, 5));
            }
        }

        foreach (Point2f click in _clicks)
        {
            Cv2.Circle(display, new Point(click.X * size.Width, click.Y * size.Height), 6, Scalar.Red, -1);
        }

        Label(display, _status, new Point(10, 28));
        Label(display, BandInfo(), new Point(10, 54));
        Label(display, "b band  w sides  l line  k kerbs  z zone  x clear  i ignore  u clear  c camera model  s save  q quit", new Point(10, size.Height - 12));
        return display;
    }

    /// <summary>
    /// The road of the camera model (ADR-0056): its far edge and, with kerbs set, its near edge 20 m to both sides of
    /// the model's origin, with a tick every 5 m. Lies on the kerbs if model and camera fit together. A road with
    /// edges that are not straight is drawn from the edges of the configuration (<c>Site:Camera:RoadEdges</c>).
    /// </summary>
    private void DrawRoadModel(Mat display, LineSegment line)
    {
        if (CameraForDisplay(display.Size()) is not { } model)
        {
            return;
        }

        var color = new Scalar(0, 140, 255);
        if (site.Camera!.RoadEdgePoints() is { Count: > 0 } mapped)
        {
            DrawRoadEdges(display, model, mapped, color);
            return;
        }

        List<double> edges = [0];
        if (site.NearKerb is float near)
        {
            Point2 kerb = line.Start + ((line.End - line.Start) * near);
            edges.Add(model.ToRoad(kerb.X, kerb.Y).Across);
        }

        foreach (double across in edges)
        {
            Point? previous = null;
            for (int along = -20; along <= 20; along++)
            {
                Point? point = RoadPoint(model, along, across, display.Size());
                if (previous is { } from && point is { } to)
                {
                    Cv2.Line(display, from, to, color, 1, LineTypes.AntiAlias);
                }

                previous = point;
            }
        }

        for (int along = -20; along <= 20; along += 5)
        {
            if (RoadPoint(model, along, edges[0], display.Size()) is { } far && RoadPoint(model, along, edges[^1], display.Size()) is { } nearPoint)
            {
                if (edges.Count > 1)
                {
                    Cv2.Line(display, far, nearPoint, color, 1, LineTypes.AntiAlias);
                }

                Cv2.Circle(display, far, 3, color, -1);
                Label(display, $"{along} m", far + new Point(4, -6));
            }
        }
    }

    private static void DrawRoadEdges(
        Mat display, CameraModel model, IReadOnlyList<IReadOnlyList<(double Along, double Across)>> edges, Scalar color)
    {
        foreach (IReadOnlyList<(double Along, double Across)> edge in edges)
        {
            Point? previous = null;
            for (int i = 1; i < edge.Count; i++)
            {
                // Pieces of at most half a meter: the lens bends a straight piece of road.
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(edge[i].Along - edge[i - 1].Along) / 0.5));
                for (int step = i == 1 ? 0 : 1; step <= steps; step++)
                {
                    double t = (double)step / steps;
                    Point? point = RoadPoint(
                        model,
                        edge[i - 1].Along + ((edge[i].Along - edge[i - 1].Along) * t),
                        edge[i - 1].Across + ((edge[i].Across - edge[i - 1].Across) * t),
                        display.Size());
                    if (previous is { } from && point is { } to)
                    {
                        Cv2.Line(display, from, to, color, 1, LineTypes.AntiAlias);
                    }

                    previous = point;
                }
            }
        }

        for (int along = -20; along <= 20; along += 5)
        {
            if (CameraModelOptions.AcrossAt(edges[0], along) is not { } first
                || RoadPoint(model, along, first, display.Size()) is not { } far)
            {
                continue;
            }

            if (edges.Count > 1 && CameraModelOptions.AcrossAt(edges[^1], along) is { } last
                && RoadPoint(model, along, last, display.Size()) is { } near)
            {
                Cv2.Line(display, far, near, color, 1, LineTypes.AntiAlias);
            }

            Cv2.Circle(display, far, 3, color, -1);
            Label(display, $"{along} m", far + new Point(4, -6));
        }
    }

    private static Point? RoadPoint(CameraModel model, double along, double across, Size size)
    {
        (double x, double y, double z) = model.OnRoad(along, across);
        return model.Project(x, y, z) is { } p && p.X >= 0 && p.X < size.Width && p.Y >= 0 && p.Y < size.Height
            ? new Point((int)Math.Round(p.X), (int)Math.Round(p.Y))
            : null;
    }

    /// <summary>Band size in image pixels and its aspect ratio next to the model's: the closer, the larger the vehicles in the detector input.</summary>
    private string BandInfo()
    {
        Rect band = site.BandRect(image.Size());
        double aspect = (double)band.Width / band.Height;
        string model = modelAspect is double m ? $", model {m:0.0}:1" : "";
        string room = site.BandRoomWarning() is null ? "" : "  - too little room beside the line";
        return $"band {band.Width}x{band.Height} = {aspect:0.0}:1{model}{room}";
    }

    /// <summary>Arrow towards the positive side of the line: vehicles moving this way are direction A.</summary>
    private void DrawDirectionHint(Mat display, LineSegment line)
    {
        Point2 direction = line.End - line.Start;
        var normal = new Point2(-direction.Y, direction.X) * (1 / direction.Length);
        Point2 middle = line.Start + (direction * 0.5f);
        Cv2.ArrowedLine(display, ToPoint(middle - (normal * 60)), ToPoint(middle + (normal * 60)), new Scalar(0, 220, 255), 2, tipLength: 0.25);
        SideLabel(display, $"A: {site.DirectionAName}", middle + (normal * 70), middle);
        SideLabel(display, $"B: {site.DirectionBName}", middle - (normal * 70), middle);
    }

    /// <summary>Label next to the line that grows away from it, so the two direction labels never overlap.</summary>
    private static void SideLabel(Mat display, string text, Point2 anchor, Point2 middle)
    {
        string ascii = Overlay.Ascii(text);
        int width = Cv2.GetTextSize(ascii, HersheyFonts.HersheySimplex, 0.6, 1, out _).Width;
        Label(display, ascii, ToPoint(anchor) + new Point(anchor.X < middle.X ? -width : 0, -10));
    }

    private static void Label(Mat image, string text, Point origin)
    {
        Cv2.PutText(image, Overlay.Ascii(text), origin + new Point(1, 1), HersheyFonts.HersheySimplex, 0.6, Scalar.Black, 3);
        Cv2.PutText(image, Overlay.Ascii(text), origin, HersheyFonts.HersheySimplex, 0.6, Scalar.White, 1);
    }

    private static Point ToPoint(Point2 point) => new((int)Math.Round(point.X), (int)Math.Round(point.Y));

    private static Rect ToRect(RelativeRect zone, Size size) =>
        new((int)(zone.X * size.Width), (int)(zone.Y * size.Height), (int)(zone.Width * size.Width), (int)(zone.Height * size.Height));
}
