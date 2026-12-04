using OpenCvSharp;
using TrafficCounter.Core;
using TrafficCounter.Core.Geometry;
using TrafficCounter.Counting;

namespace TrafficCounter.Pipeline;

public sealed class RelativePoint
{
    public float X { get; set; }

    public float Y { get; set; }
}

/// <summary>Rectangle as fractions of the frame size.</summary>
public sealed class RelativeRect
{
    public float X { get; set; }

    public float Y { get; set; }

    public float Width { get; set; }

    public float Height { get; set; }

    public bool Contains(float x, float y) => x >= X && x <= X + Width && y >= Y && y <= Y + Height;

    public bool OverlapsRows(float top, float bottom) => Y < bottom && Y + Height > top;
}

/// <summary>
/// Calibrated camera with lens distortion and the road plane (ADR-0056); see <see cref="Counting.CameraModel"/> for the
/// meaning of the values. Pixels refer to the full camera image of <see cref="ReferenceWidth"/> ×
/// <see cref="ReferenceHeight"/>; world coordinates are meters in a local east/north/up frame. Fitted from geodata
/// and image points (private repo, <c>config/reference/geo</c>).
/// </summary>
public sealed class CameraModelOptions
{
    public double ReferenceWidth { get; set; } = 1920;

    public double ReferenceHeight { get; set; } = 1080;

    public double Focal { get; set; }

    public double PrincipalX { get; set; }

    public double PrincipalY { get; set; }

    public double K1 { get; set; }

    public double DistortionScale { get; set; } = 960;

    // Arrays start empty: the configuration binder appends configured items to existing ones.
    public double[] Rotation { get; set; } = [];

    public double[] Center { get; set; } = [];

    public double[] Ground { get; set; } = [];

    public double[] RoadOrigin { get; set; } = [];

    public double[] RoadAxis { get; set; } = [];

    public double[] AcrossAxis { get; set; } = [];

    /// <summary>
    /// The real road edges for the calibrator's overlay (ADR-0070), where they are not straight: one line per edge,
    /// each a list of positions on the road in meters, along and across in turn, ordered along the road. The far
    /// edge first. Empty: straight edges through the kerb marks. Not used for counting or speeds.
    /// </summary>
    public double[][] RoadEdges { get; set; } = [];

    /// <summary>Rows of the reference image the processed frames hold (set for recordings of a band).</summary>
    public double CropTop { get; set; }

    public double CropHeight { get; set; } = 1;

    public CameraModel Model
    {
        get
        {
            Require(Rotation, 3, nameof(Rotation));
            Require(Center, 3, nameof(Center));
            Require(Ground, 3, nameof(Ground));
            Require(RoadOrigin, 2, nameof(RoadOrigin));
            Require(RoadAxis, 2, nameof(RoadAxis));
            Require(AcrossAxis, 2, nameof(AcrossAxis));
            return new(
                ReferenceWidth, ReferenceHeight, Focal, PrincipalX, PrincipalY, K1, DistortionScale, Rotation, Center,
                Ground, RoadOrigin, RoadAxis, AcrossAxis)
            {
                CropTop = CropTop,
                CropHeight = CropHeight,
            };
        }
    }

    /// <summary>The road edges as points (meters along and across); edges with fewer than two points are left out.</summary>
    public IReadOnlyList<IReadOnlyList<(double Along, double Across)>> RoadEdgePoints()
    {
        var edges = new List<IReadOnlyList<(double Along, double Across)>>();
        foreach (double[] edge in RoadEdges)
        {
            if (edge.Length % 2 != 0)
            {
                throw new InvalidOperationException(
                    $"Site:Camera:RoadEdges holds along and across in turn; an edge has {edge.Length} values.");
            }

            if (edge.Length >= 4)
            {
                edges.Add([.. Enumerable.Range(0, edge.Length / 2).Select(i => (edge[2 * i], edge[(2 * i) + 1]))]);
            }
        }

        return edges;
    }

    /// <summary>Where an edge is across the road at a position along it; null outside the edge.</summary>
    public static double? AcrossAt(IReadOnlyList<(double Along, double Across)> edge, double along)
    {
        for (int i = 1; i < edge.Count; i++)
        {
            (double a0, double c0) = edge[i - 1];
            (double a1, double c1) = edge[i];
            if (along >= Math.Min(a0, a1) && along <= Math.Max(a0, a1) && Math.Abs(a1 - a0) > 1e-9)
            {
                return c0 + ((c1 - c0) * (along - a0) / (a1 - a0));
            }
        }

        return null;
    }

    public CameraModelOptions ForCrop(float top, float bottom)
    {
        var cropped = (CameraModelOptions)MemberwiseClone();
        cropped.CropTop = CropTop + (top * CropHeight);
        cropped.CropHeight = (bottom - top) * CropHeight;
        return cropped;
    }

    private static void Require(double[] values, int length, string name)
    {
        if (values.Length != length)
        {
            throw new InvalidOperationException(
                $"Site:Camera:{name} needs {length} values, the configuration has {values.Length}.");
        }
    }
}

/// <summary>
/// Site-specific geometry (private configuration, written by the calibrator). All positions are fractions of the
/// frame size, so they stay valid when the resolution changes.
/// </summary>
public sealed class SiteOptions
{
    public string CameraName { get; set; } = "street";

    /// <summary>
    /// Direction A = crossing onto the right-hand side of the line, looking from <see cref="LineStart"/> to
    /// <see cref="LineEnd"/>. For a line drawn from the far kerb (top) to the near kerb (bottom), A is right-to-left.
    /// </summary>
    public string DirectionAName { get; set; } = "A";

    public string DirectionBName { get; set; } = "B";

    /// <summary>Top of the evaluation band as fraction of the frame height (ADR-0020).</summary>
    public float BandTop { get; set; }

    public float BandBottom { get; set; } = 1;

    /// <summary>
    /// Left and right edge of the evaluation band as fractions of the frame width (ADR-0040); default the full
    /// width. Leaves out distorted or disturbed image edges, and a band closer to the model's aspect ratio makes
    /// every vehicle larger in the detector input.
    /// </summary>
    public float BandLeft { get; set; }

    public float BandRight { get; set; } = 1;

    public RelativePoint LineStart { get; set; } = new() { X = 0.5f, Y = 0.3f };

    public RelativePoint LineEnd { get; set; } = new() { X = 0.5f, Y = 0.9f };

    /// <summary>Hysteresis around the line as fraction of the frame width (≈ 10 px at 1920).</summary>
    public float HysteresisFraction { get; set; } = 0.005f;

    /// <summary>Distance beyond the line before a passage is emitted, fraction of the frame width (≈ 300 px at 1920).</summary>
    public float EmitDistanceFraction { get; set; } = 0.15f;

    public float SegmentMargin { get; set; } = 0.1f;

    public int MinTrackFrames { get; set; } = 3;

    /// <summary>
    /// Position of the far and near kerb along the counting line (0 = start, 1 = end). Passages with a
    /// <c>LinePosition</c> outside this range were on a sidewalk (ADR-0020); used by the evaluation.
    /// </summary>
    public float? FarKerb { get; set; }

    public float? NearKerb { get; set; }

    /// <summary>
    /// Speed scale (stage 5, ADR-0015): meters covered by the full image width at the far and at the near kerb.
    /// Null: no speeds. Estimated from car lengths with "Regression --calibrate-speed", later from measured points.
    /// </summary>
    public float? FarKerbMetersPerImageWidth { get; set; }

    public float? NearKerbMetersPerImageWidth { get; set; }

    /// <summary>
    /// Camera model (ADR-0056): with it, speeds are measured in meters on the road from the camera-near box edges, and
    /// the kerb scales above are not used for speeds. Null: linear scale between the kerbs.
    /// </summary>
    public CameraModelOptions? Camera { get; set; }

    /// <summary>
    /// Motorcycles slower than this on a sidewalk (outside the kerbs) are not counted: a motorcycle does not ride at
    /// walking pace on the sidewalk, but the detector takes prams, walkers and pushed bikes for one. Null: off.
    /// Needs the kerbs and the speed scale. Bicycles on the sidewalk still count (ADR-0020).
    /// </summary>
    public float? SidewalkMotorcycleMaxKmh { get; set; } = 10;

    /// <summary>
    /// E-scooters slower than this are not counted, on the sidewalk and on the road: pedestrians are now and then taken
    /// for an e-scooter, at 2–8 km/h, also when they cross the road at the counting line, while e-scooters ride at 12 km/h
    /// or more. A pushed e-scooter is not counted either. Needs the speed scale, not the kerbs. Null: off (ADR-0048,
    /// ADR-0050).
    /// </summary>
    public float? SlowEScooterMaxKmh { get; set; } = 8;

    /// <summary>
    /// Bicycles slower than this are not counted: the detector takes a pedestrian with a pram, a walker or a parcel
    /// for a bicycle now and then, at 3–6 km/h, while the slowest cyclists of the reference videos ride at 6 km/h and
    /// nearly all at 10 km/h or more. A pushed bicycle is not counted either. Needs the speed scale. Null: off
    /// (ADR-0068).
    /// </summary>
    public float? SlowBicycleMaxKmh { get; set; } = 5.5f;

    /// <summary>
    /// True if the passage is a pram, a walker or a pedestrian taken for a motorcycle, an e-scooter or a bicycle (see
    /// <see cref="SidewalkMotorcycleMaxKmh"/>, <see cref="SlowEScooterMaxKmh"/>, <see cref="SlowBicycleMaxKmh"/>).
    /// </summary>
    public bool IsPseudoVehicle(VehicleClass vehicleClass, float? speedKmh, float linePosition) => vehicleClass switch
    {
        VehicleClass.Motorcycle => SidewalkMotorcycleMaxKmh is float limit && speedKmh is float speed && speed < limit
            && FarKerb is float far && NearKerb is float near
            && (linePosition < Math.Min(far, near) || linePosition > Math.Max(far, near)),
        VehicleClass.EScooter => SlowEScooterMaxKmh is float limit && speedKmh is float speed && speed < limit,
        VehicleClass.Bicycle => SlowBicycleMaxKmh is float limit && speedKmh is float speed && speed < limit,
        _ => false,
    };

    /// <summary>Half width of the speed measuring zone around the counting line, as a fraction of the image width.</summary>
    public float SpeedZoneFraction { get; set; } = 0.2f;

    /// <summary>
    /// Shortest observation inside the speed zone that still gives a speed, in seconds. 0.4 s left fast cars on the near
    /// lane without a speed; 0.25 s still needs at least five positions (MinSamples), at 15 fps about 0.27 s.
    /// </summary>
    public float SpeedMinSeconds { get; set; } = 0.25f;

    /// <summary>
    /// Fewest positions that give a speed (ADR-0056). Fits through five or six positions were up to 10 % off.
    /// </summary>
    public int SpeedMinSamples { get; set; } = 8;

    /// <summary>
    /// Positions the speed zone grows to reach, up to <see cref="SpeedMaxZoneFraction"/> (ADR-0062). With few positions
    /// the speed of a fast vehicle depends on where in the zone they lie.
    /// </summary>
    public int SpeedWantedSamples { get; set; } = 12;

    /// <summary>Largest half width the speed zone grows to for fast vehicles, as a fraction of the image width.</summary>
    public float SpeedMaxZoneFraction { get; set; } = 0.41667f;

    /// <summary>
    /// A track standing this long, in seconds, starts its class votes and speed over when it moves off (ADR-0052);
    /// 0 switches this off.
    /// </summary>
    public float StandingResetSeconds { get; set; } = 2f;

    /// <summary>
    /// How far beyond the line, as a fraction of the image width, a track that ends must have got to be counted
    /// (machines rolling a little over the line); 0 counts any crossing.
    /// </summary>
    public float MinEndBeyondFraction { get; set; }

    /// <summary>
    /// A track first seen at most this far beyond the line, as a fraction of the image width, and driving away from
    /// it from its first frames is counted: the vehicle crossed before it was detected (ADR-0065). 0 switches this off.
    /// </summary>
    public float LateStartFraction { get; set; } = 0.08f;

    /// <summary>
    /// Two motor-vehicle passages in the same direction within this many seconds are one vehicle, wherever they
    /// cross the line (ADR-0066). 0 switches this off.
    /// </summary>
    public float DuplicateSeconds { get; set; } = 0.9f;

    /// <summary>
    /// A two-wheeler track that lay inside the box of one motor-vehicle track on the same ground line in at least
    /// this share of its frames is a part of that vehicle and is not counted (ADR-0072). 0 switches this off.
    /// </summary>
    public float PartOfVehicleShare { get; set; } = 0.5f;

    /// <summary>
    /// A track that ends with the front edge of its box at most this far before the line, as a fraction of the image
    /// width, while driving towards it at speed is counted: the vehicle was no longer detected at the line
    /// (ADR-0074). 0 switches this off.
    /// </summary>
    public float EarlyEndFraction { get; set; } = 0.04f;

    /// <summary>Decides the class with votes weighted by box width (cut-off boxes at the edge count less, ADR-0052).</summary>
    public bool WeighVotesByWidth { get; set; } = true;

    /// <summary>
    /// Site coordinates for the sun position (day/dusk/night, ADR-0017). One decimal (about 10 km) is enough;
    /// the precision is the operator's choice. Location data – private configuration only.
    /// </summary>
    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    /// <summary>Static image regions (facades, poles, kerbs) for camera drift detection (ADR-0019).</summary>
    public List<RelativeRect> StaticZones { get; set; } = [];

    /// <summary>
    /// Areas off the road where vehicles are parked, e.g. driveways (ADR-0025). Detections whose ground point
    /// (bottom center of the box) lies inside are dropped before tracking. Must not touch the carriageway.
    /// </summary>
    public List<RelativeRect> IgnoreZones { get; set; } = [];

    /// <summary>Rows of the carriageway between the kerbs (fractions of the frame height), if the kerbs are set.</summary>
    public (float Top, float Bottom)? CarriagewayRows => FarKerb is float far && NearKerb is float near
        ? (Math.Min(RowAt(far), RowAt(near)), Math.Max(RowAt(far), RowAt(near)))
        : null;

    /// <summary>Rows spanned by the counting line: carriageway and sidewalks.</summary>
    public (float Top, float Bottom) LineRows => (Math.Min(LineStart.Y, LineEnd.Y), Math.Max(LineStart.Y, LineEnd.Y));

    /// <summary>True if a detection with this ground point (fractions of the frame) is to be ignored.</summary>
    public bool IsIgnored(float x, float y) => IgnoreZones.Any(z => z.Contains(x, y));

    private float RowAt(float linePosition) => LineStart.Y + (linePosition * (LineEnd.Y - LineStart.Y));

    public void Validate()
    {
        if (BandTop < 0 || BandBottom > 1 || BandTop >= BandBottom)
        {
            throw new InvalidOperationException($"Invalid evaluation band {BandTop}..{BandBottom}; expected 0 ≤ top < bottom ≤ 1.");
        }

        if (BandLeft < 0 || BandRight > 1 || BandLeft >= BandRight)
        {
            throw new InvalidOperationException($"Invalid evaluation band {BandLeft}..{BandRight} (left..right); expected 0 ≤ left < right ≤ 1.");
        }

        foreach (RelativePoint point in new[] { LineStart, LineEnd })
        {
            if (point.X is < 0 or > 1 || point.Y is < 0 or > 1)
            {
                throw new InvalidOperationException("Counting line points must lie within the frame (0..1).");
            }
        }

        if (LineStart.X == LineEnd.X && LineStart.Y == LineEnd.Y)
        {
            throw new InvalidOperationException("Counting line start and end must differ.");
        }

        if (CarriagewayRows is { } road && IgnoreZones.Any(z => z.OverlapsRows(road.Top, road.Bottom)))
        {
            throw new InvalidOperationException("Ignore zones must not overlap the carriageway between the kerbs.");
        }
    }

    /// <summary>
    /// Geometry for a recording that stores only the horizontal band <paramref name="top"/>..<paramref name="bottom"/>
    /// of the camera image (record --band): vertical positions are re-expressed relative to that band. A counting
    /// line reaching beyond the band is cut where it leaves it, keeping its direction, and the kerb positions along
    /// it are converted to the shorter line, so they still mark the same points of the road.
    /// </summary>
    public SiteOptions ForCrop(float top, float bottom)
    {
        float height = bottom - top;
        float Map(float y) => Math.Clamp((y - top) / height, 0, 1);
        var cropped = (SiteOptions)MemberwiseClone();
        cropped.BandTop = Map(BandTop);
        cropped.BandBottom = Map(BandBottom);

        // Part of the line inside the band, as parameters 0..1 along the original line.
        float t0 = 0, t1 = 1;
        float dy = LineEnd.Y - LineStart.Y;
        if (Math.Abs(dy) > 1e-6f)
        {
            float atTop = (top - LineStart.Y) / dy;
            float atBottom = (bottom - LineStart.Y) / dy;
            t0 = Math.Clamp(Math.Min(atTop, atBottom), 0, 1);
            t1 = Math.Clamp(Math.Max(atTop, atBottom), 0, 1);
        }

        RelativePoint At(float t) => new()
        {
            X = LineStart.X + (t * (LineEnd.X - LineStart.X)),
            Y = Map(LineStart.Y + (t * dy)),
        };
        float? Along(float? position) => position is float p && t1 > t0 ? (p - t0) / (t1 - t0) : position;
        cropped.LineStart = At(t0);
        cropped.LineEnd = At(t1);
        cropped.FarKerb = Along(FarKerb);
        cropped.Camera = Camera?.ForCrop(top, bottom);
        cropped.NearKerb = Along(NearKerb);
        cropped.StaticZones = [];
        cropped.IgnoreZones = [.. IgnoreZones.Select(z =>
        {
            float zoneTop = Map(z.Y);
            return new RelativeRect { X = z.X, Y = zoneTop, Width = z.Width, Height = Map(z.Y + z.Height) - zoneTop };
        }).Where(z => z.Height > 0)];
        return cropped;
    }

    public Rect BandRect(Size frame)
    {
        int top = (int)Math.Round(BandTop * frame.Height);
        int bottom = (int)Math.Round(BandBottom * frame.Height);
        int left = (int)Math.Round(BandLeft * frame.Width);
        int right = (int)Math.Round(BandRight * frame.Width);
        return new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    /// <summary>
    /// Room the counting needs on each side of the line, as a fraction of the frame width: the distance a vehicle
    /// travels past the line before its passage is emitted, or the speed zone, whichever is larger, plus a margin
    /// for the tracker to pick a vehicle up before it reaches the line.
    /// </summary>
    public float RequiredRoomBesideLine => Math.Max(EmitDistanceFraction, SpeedZoneFraction) + 0.05f;

    /// <summary>
    /// Warning if the band leaves too little room beside the counting line (null if it is fine): vehicles would
    /// leave the band before their passage is complete, or before their speed can be measured.
    /// </summary>
    public string? BandRoomWarning()
    {
        float lineLeft = Math.Min(LineStart.X, LineEnd.X);
        float lineRight = Math.Max(LineStart.X, LineEnd.X);
        float room = Math.Min(lineLeft - BandLeft, BandRight - lineRight);
        return room < RequiredRoomBesideLine
            ? $"Only {room:P0} of the image width between the counting line and the band edge; at least {RequiredRoomBesideLine:P0} are needed."
            : null;
    }

    public LineSegment Line(Size frame) => new(
        new Point2(LineStart.X * frame.Width, LineStart.Y * frame.Height),
        new Point2(LineEnd.X * frame.Width, LineEnd.Y * frame.Height));

    public CountingSettings CountingSettings(Size frame) => new(
        Line(frame),
        HysteresisPixels: HysteresisFraction * frame.Width,
        SegmentMargin: SegmentMargin,
        EmitDistancePixels: EmitDistanceFraction * frame.Width,
        MinTrackFrames: MinTrackFrames,
        StandingSeconds: StandingResetSeconds,
        MinEndBeyondPixels: MinEndBeyondFraction * frame.Width,
        WeighVotesByWidth: WeighVotesByWidth,
        LateStartPixels: LateStartFraction * frame.Width,
        DuplicateAnyPositionSeconds: DuplicateSeconds,
        PartOfVehicleShare: PartOfVehicleShare,
        EarlyEndPixels: EarlyEndFraction * frame.Width,
        Speed: FarKerbMetersPerImageWidth is float far && NearKerbMetersPerImageWidth is float near
            && FarKerb is float farKerb && NearKerb is float nearKerb
            ? new SpeedSettings(
                far / frame.Width, near / frame.Width, farKerb, nearKerb, ZonePixels: SpeedZoneFraction * frame.Width,
                MinSamples: SpeedMinSamples, MinSeconds: SpeedMinSeconds, MaxZonePixels: SpeedMaxZoneFraction * frame.Width,
                Camera: Camera?.Model.ForFrame(frame.Width, frame.Height), WantedSamples: SpeedWantedSamples)
            : null);
}
