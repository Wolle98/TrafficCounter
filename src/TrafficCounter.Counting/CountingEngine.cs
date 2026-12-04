using TrafficCounter.Core;
using TrafficCounter.Core.Geometry;

namespace TrafficCounter.Counting;

/// <summary>
/// Turns tracker output into passage events: a track is counted once when its bottom-center point
/// crosses the counting line (ADR-0009, refined by ADR-0020). Trailers are counted with their towing vehicle
/// (ADR-0013, see <see cref="TrailerSettings"/>). Not thread-safe; feed it from the pipeline thread only.
/// </summary>
public sealed class CountingEngine(CountingSettings settings)
{
    private readonly Dictionary<int, TrackState> _tracks = [];
    private readonly TrailerSettings _trailers = settings.Trailers ?? TrailerSettings.Default;
    private readonly List<VehiclePassageEvent> _recent = [];
    private readonly List<UncountedTrack> _uncounted = [];
    private readonly CaptureRate _captureRate = new();

    /// <summary>
    /// Bicycles, e-scooters and motorcycles neither tow nor are trailers: riders in line keep a constant gap like a
    /// coupling and would otherwise be counted as one with a trailer.
    /// </summary>
    private static bool IsTwoWheeler(VehicleClass vehicleClass) =>
        vehicleClass is VehicleClass.Bicycle or VehicleClass.EScooter or VehicleClass.Motorcycle;

    public int ActiveTrackCount => _tracks.Count;

    /// <summary>
    /// True while a track is at the line or has crossed it without being emitted yet. A motion gate must then keep
    /// the detector running: a vehicle standing there produces no motion, and while detection is skipped the
    /// tracker would drop it (stationary timeout shorter than the longest skip) and its passage would be lost.
    /// </summary>
    public bool HasPendingPassages => _tracks.Values.Any(s => !s.Emitted
        && (s.Crossing is not null || (s.LastDistance is float d && MathF.Abs(d) <= settings.EmitDistancePixels)));

    /// <summary>Tracks currently recognised as trailers (for the debug preview).</summary>
    public IEnumerable<int> TrailerTrackIds => _tracks.Values.Where(s => s.IsTrailer).Select(s => s.TrackId);

    /// <summary>Tracks that ended in the last <see cref="Process"/> call without being counted, to explain missed vehicles.</summary>
    public IReadOnlyList<UncountedTrack> Uncounted => _uncounted;

    /// <summary>Normal frame rate of the source, from the frames noted so far (ADR-0063); null if not known yet.</summary>
    public double? NormalCaptureRate => _captureRate.PerSecond;

    /// <summary>
    /// Notes a frame of the source that is not processed (e.g. skipped by the motion gate), so the normal frame rate
    /// is known from all frames (ADR-0063).
    /// </summary>
    public void NoteCapture(DateTimeOffset timestamp, long captureSequence) => _captureRate.Add(timestamp, captureSequence);

    /// <param name="result">Tracker output of one frame.</param>
    /// <param name="captureSequence">
    /// Sequence number the source gave the frame (counting all frames it delivered); null if unknown. Without it a
    /// stalled stream cannot be recognised and speeds are not checked for it (ADR-0063).
    /// </param>
    public IReadOnlyList<VehiclePassageEvent> Process(TrackingResult result, long? captureSequence = null)
    {
        List<VehiclePassageEvent> passages = [];
        _uncounted.Clear();
        if (captureSequence is long sequence)
        {
            _captureRate.Add(result.Timestamp, sequence);
        }

        foreach (TrackedObject obj in result.Active)
        {
            if (!_tracks.TryGetValue(obj.TrackId, out TrackState? state))
            {
                state = new TrackState(obj.TrackId);
                _tracks.Add(obj.TrackId, state);
            }

            Observe(state, obj, result.Timestamp, captureSequence);
        }

        UpdateCouplings(result.Active, result.Timestamp);
        if (settings.PartOfVehicleShare > 0)
        {
            NoteParts(result.Active);
        }

        if (settings.LateStartPixels > 0)
        {
            foreach (TrackedObject obj in result.Active)
            {
                ConsiderLateStart(_tracks[obj.TrackId], obj, result);
            }
        }

        foreach (TrackedObject obj in result.Active)
        {
            TrackState state = _tracks[obj.TrackId];
            if (IsReadyToEmit(state)
                && state.DistanceBeyondLine >= settings.EmitDistancePixels
                && (result.Timestamp - state.Crossing!.Value.At).TotalSeconds >= settings.EmitDelaySeconds)
            {
                AddOrReport(passages, state);
            }
        }

        foreach (int trackId in result.RemovedTrackIds)
        {
            if (_tracks.TryGetValue(trackId, out TrackState? state))
            {
                ConsiderEarlyEnd(state);
                if (IsReadyToEmit(state) && state.EndedWhereItStood(settings.StandingRadiusRatio))
                {
                    _uncounted.Add(state.ToUncounted(UncountedReason.StoodStill));
                }
                else if (IsReadyToEmit(state) && (state.EarlyEnd || (state.EndedOnFarSide && state.DistanceBeyondLine >= settings.MinEndBeyondPixels)))
                {
                    AddOrReport(passages, state);
                }
                else if (!state.Emitted)
                {
                    _uncounted.Add(state.ToUncounted(UncountedReasonOf(state)));
                }
            }

            _tracks.Remove(trackId);
        }

        return passages;
    }

    /// <summary>Emits all counted but not yet emitted passages, e.g. on shutdown, and resets the engine.</summary>
    public IReadOnlyList<VehiclePassageEvent> Flush()
    {
        List<VehiclePassageEvent> passages = [];
        foreach (TrackState state in _tracks.Values.Where(s => IsReadyToEmit(s) && s.EndedOnFarSide && !IsPartOfVehicle(s)).ToList())
        {
            Add(passages, Emit(state));
        }

        _tracks.Clear();
        _recent.Clear();
        return passages;
    }

    private void AddOrReport(List<VehiclePassageEvent> passages, TrackState state)
    {
        if (IsPartOfVehicle(state))
        {
            state.Drop();
            _uncounted.Add(state.ToUncounted(UncountedReason.PartOfVehicle));
        }
        else if (!Add(passages, Emit(state)))
        {
            _uncounted.Add(state.ToUncounted(UncountedReason.Duplicate));
        }
    }

    private UncountedReason UncountedReasonOf(TrackState state) =>
        state.IsTrailer || IsTrailerClass(state) ? UncountedReason.Trailer
        : state.Crossing is null ? UncountedReason.NotCrossed
        : state.Frames < settings.MinTrackFrames ? UncountedReason.TooShort
        : state.EndedOnFarSide ? UncountedReason.EndedAtLine
        : UncountedReason.TurnedBack;

    /// <summary>
    /// Adds a passage unless it is a second track of a vehicle already counted (see
    /// <see cref="CountingSettings.DuplicateSeconds"/>, <see cref="CountingSettings.DuplicateAnyPositionSeconds"/> and
    /// <see cref="CountingSettings.LateStartDuplicateSeconds"/>).
    /// </summary>
    /// <returns>False if it was dropped as a duplicate.</returns>
    private bool Add(List<VehiclePassageEvent> passages, VehiclePassageEvent passage)
    {
        // Passages are not emitted in the order of their crossings: a track that stops just beyond the line is
        // emitted when it ends, long after the vehicles that crossed after it. Keep what a crossing still waiting
        // to be emitted may have to be compared with.
        DateTimeOffset oldest = passage.PassedAt;
        foreach (TrackState state in _tracks.Values)
        {
            if (!state.Emitted && state.Crossing is { } crossing && crossing.At < oldest)
            {
                oldest = crossing.At;
            }
        }

        _recent.RemoveAll(r => (oldest - r.PassedAt).TotalSeconds > 10);
        bool duplicate = !IsTwoWheeler(passage.Class) && _recent.Any(r =>
            r.Direction == passage.Direction && !IsTwoWheeler(r.Class)
            && ((passage.PassedAt - r.PassedAt).Duration().TotalSeconds <= settings.DuplicateAnyPositionSeconds
                || ((passage.PassedAt - r.PassedAt).Duration().TotalSeconds <= settings.DuplicateSeconds
                    && MathF.Abs(passage.LinePosition - r.LinePosition) <= settings.DuplicateLineTolerance)));
        // A late start says little about where exactly the vehicle crossed: its track may sit on a part of a vehicle
        // whose own track crosses too (the front of a bus, a headlight cone ahead of a car), or continue a track
        // that broke off behind the line. Any passage in the same direction at about the same time is that vehicle.
        duplicate |= _recent.Any(r =>
            r.Direction == passage.Direction
            && (r.Track?.LateStart == true || passage.Track?.LateStart == true)
            && (passage.PassedAt - r.PassedAt).Duration().TotalSeconds <= settings.LateStartDuplicateSeconds);
        if (duplicate)
        {
            return false;
        }

        _recent.Add(passage);
        passages.Add(passage);
        return true;
    }

    // A track detected as a trailer is never a vehicle of its own, even if no towing vehicle was found (ADR-0047).
    private bool IsReadyToEmit(TrackState state) =>
        !state.Emitted && !state.IsTrailer && state.Crossing is not null && state.Frames >= settings.MinTrackFrames
        && !IsTrailerClass(state);

    // Either vote: the unweighted one steers coupling, the stored class comes from the weighted one.
    private bool IsTrailerClass(TrackState state) =>
        state.LeadingClass == VehicleClass.Trailer || state.FinalClass(settings.WeighVotesByWidth) == VehicleClass.Trailer;

    private VehiclePassageEvent Emit(TrackState state)
    {
        int trailers = _tracks.Values.Count(s => s.IsTrailer && Root(s) == state.TrackId);
        return state.Emit(trailers, settings.Speed, settings.WeighVotesByWidth, _captureRate.PerSecond);
    }

    /// <summary>Towing vehicle at the head of a chain of trailers (tractor with two trailers).</summary>
    private int Root(TrackState trailer)
    {
        TrackState current = trailer;
        for (int i = 0; i < 10 && current.LeaderId is int leader && _tracks.TryGetValue(leader, out TrackState? next); i++)
        {
            current = next;
        }

        return current.TrackId;
    }

    private void Observe(TrackState state, TrackedObject obj, DateTimeOffset timestamp, long? captureSequence)
    {
        Point2 point = obj.Box.BottomCenter;
        float distance = settings.Line.SignedDistance(point);

        state.Frames++;
        if (state.Frames == 1)
        {
            state.FirstTimestamp = timestamp;
            state.FirstDistance = distance;
        }
        else if (settings.StandingSeconds > 0 && state.Crossing is null
            && state.MovesOffAfterStanding(point, settings.StandingRadiusRatio * obj.Box.Height, timestamp, settings.StandingSeconds))
        {
            state.FirstTimestamp = timestamp;
            state.FirstDistance = distance;
            state.LateStartDecided = true; // it stood there: it did not come across the line unseen
            state.Stood = true;
        }

        // A standing vehicle shows the same view frame after frame, often half hidden or cut off; its votes would
        // outweigh those of the drive past the line (a tipper unloading beyond the line turned into a trailer).
        bool rests = settings.StandingSeconds > 0
            && state.Rests(point, settings.StandingRadiusRatio * obj.Box.Height, timestamp, settings.StandingSeconds);
        if (!rests)
        {
            state.Vote(obj.Class, obj.Confidence, obj.Box.Width);
        }

        state.UpdateVelocity(point.X, timestamp);
        if (settings.Speed is { } speed && MathF.Abs(distance) <= MathF.Max(speed.ZonePixels, speed.MaxZonePixels))
        {
            state.AddSpeedSample(timestamp, obj.Box, settings.Line.Project(point), distance, captureSequence);
        }

        // Remember when the point last changed sides, interpolated between the two frames.
        if (state.LastDistance is float last && last != 0 && distance != 0 && MathF.Sign(last) != MathF.Sign(distance))
        {
            float fraction = MathF.Abs(last) / (MathF.Abs(last) + MathF.Abs(distance));
            state.LastSignChangeAt = state.LastTimestamp + ((timestamp - state.LastTimestamp) * fraction);
        }

        state.LastDistance = distance;
        state.LastTimestamp = timestamp;
        state.LastBox = obj.Box;
        state.WidestWidth = MathF.Max(state.WidestWidth, obj.Box.Width);
        state.RestsNow = rests;
        if (rests && state.Crossing is null)
        {
            state.StoodBeforeCrossingAt ??= point;
        }

        if (MathF.Abs(distance) < settings.HysteresisPixels)
        {
            return;
        }

        int side = MathF.Sign(distance);
        if (state.EstablishedSide is int previousSide && previousSide != side && state.Crossing is null)
        {
            float position = settings.Line.Project(point);
            if (position >= -settings.SegmentMargin && position <= 1 + settings.SegmentMargin)
            {
                state.Crossing = new Crossing(side, state.LastSignChangeAt ?? timestamp, position);
            }
        }

        state.EstablishedSide = side;
    }

    /// <summary>
    /// Counts a track that was first seen just beyond the line and has driven away from it ever since: the vehicle
    /// crossed before it was detected (ADR-0065). Decided once, <see cref="CountingSettings.LateStartSeconds"/> after
    /// the first frame. Whether another track already covers the vehicle shows when the passages are emitted
    /// (<see cref="Add"/>).
    /// </summary>
    private void ConsiderLateStart(TrackState state, TrackedObject obj, TrackingResult result)
    {
        if (state.LateStartDecided || state.Crossing is not null || state.LastDistance is not float last)
        {
            return;
        }

        double elapsed = (result.Timestamp - state.FirstTimestamp).TotalSeconds;
        if (state.Frames < settings.MinTrackFrames || elapsed < settings.LateStartSeconds)
        {
            return;
        }

        state.LateStartDecided = true;
        int side = MathF.Sign(last);
        float start = state.FirstDistance * side; // beyond the line at the first frame, towards the side it is on now
        float speed = (last - state.FirstDistance) * side / (float)elapsed;
        float position = settings.Line.Project(obj.Box.BottomCenter);
        if (side == 0 || MathF.Abs(last) < settings.HysteresisPixels
            || start < -settings.HysteresisPixels || start > settings.LateStartPixels
            || speed < settings.LateStartMinSpeedRatio * obj.Box.Height
            || position < -settings.SegmentMargin || position > 1 + settings.SegmentMargin)
        {
            return;
        }

        state.Crossing = new Crossing(side, state.FirstTimestamp - TimeSpan.FromSeconds(MathF.Max(0, start) / speed), position);
        state.EstablishedSide = side;
        state.LateStart = true;
    }

    /// <summary>Notes for each track the motor-vehicle track whose box it lies in, on the same ground line (ADR-0072).</summary>
    private void NoteParts(IReadOnlyList<TrackedObject> active)
    {
        foreach (TrackedObject part in active)
        {
            foreach (TrackedObject whole in active)
            {
                if (whole.TrackId != part.TrackId && !IsTwoWheeler(_tracks[whole.TrackId].LeadingClass) && LiesWithin(part.Box, whole.Box))
                {
                    _tracks[part.TrackId].NoteInside(whole.TrackId);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// True if <paramref name="part"/> is the smaller box, lies inside <paramref name="whole"/> and stands on the same
    /// ground line: it occupies road that the other vehicle occupies. A cyclist beside a car stands on another line.
    /// </summary>
    private static bool LiesWithin(BoundingBox part, BoundingBox whole)
    {
        float tolerance = 0.1f * whole.Height;
        return part.Width * part.Height < whole.Width * whole.Height
            && part.Left >= whole.Left - tolerance && part.Right <= whole.Right + tolerance
            && part.Top >= whole.Top - tolerance && MathF.Abs(part.Bottom - whole.Bottom) <= tolerance;
    }

    /// <summary>
    /// True if the track is a two-wheeler that lay inside one motor-vehicle track for most of its frames, and that
    /// vehicle crossed the line too: then the vehicle is counted by its own track (ADR-0072).
    /// </summary>
    private bool IsPartOfVehicle(TrackState state)
    {
        if (settings.PartOfVehicleShare <= 0 || !IsTwoWheeler(state.FinalClass(settings.WeighVotesByWidth)))
        {
            return false;
        }

        // A few frames of a piece of a vehicle whose own track crossed at that moment, counted or still to be emitted.
        if (state.Crossing is { } own && (state.LastTimestamp - state.FirstTimestamp).TotalSeconds < settings.PartOfVehicleMaxSeconds
            && (_recent.Any(r => !IsTwoWheeler(r.Class) && r.Direction == own.Direction
                    && (r.PassedAt - own.At).Duration().TotalSeconds <= settings.PartOfVehicleMaxSeconds)
                || _tracks.Values.Any(o => o != state && !o.Emitted && !o.IsTrailer && !IsTwoWheeler(o.LeadingClass)
                    && o.Crossing is { } other && other.Side == own.Side
                    && (other.At - own.At).Duration().TotalSeconds <= settings.PartOfVehicleMaxSeconds)))
        {
            return true;
        }

        if (state.Carrier is not { } carrier
            || carrier.Frames < settings.MinTrackFrames || carrier.Frames < settings.PartOfVehicleShare * state.Frames)
        {
            return false;
        }

        return _recent.Any(r => r.TrackId == carrier.TrackId)
            || (_tracks.TryGetValue(carrier.TrackId, out TrackState? whole) && whole.Crossing is not null && !whole.IsTrailer);
    }

    /// <summary>
    /// Counts a track that ended before its point crossed the line, with the front edge of its last box at the line
    /// and driving towards it at speed: the vehicle crossed without being detected any more (ADR-0074). The crossing
    /// time is extrapolated; like a late start the passage gives way to any other passage of that moment.
    /// </summary>
    private void ConsiderEarlyEnd(TrackState state)
    {
        if (settings.EarlyEndPixels <= 0 || state.Crossing is not null || state.Emitted || state.IsTrailer || state.Stood
            || state.LastDistance is not float last || state.Frames < settings.MinTrackFrames)
        {
            return;
        }

        double elapsed = (state.LastTimestamp - state.FirstTimestamp).TotalSeconds;
        int side = MathF.Sign(last);
        if (side == 0 || elapsed < settings.LateStartSeconds || MathF.Abs(last) < settings.HysteresisPixels)
        {
            return;
        }

        BoundingBox box = state.LastBox;
        float front = state.VelocityX < 0 ? box.Left : box.Right;
        var frontPoint = new Point2(front, box.Bottom);
        float frontBefore = settings.Line.SignedDistance(frontPoint) * side; // negative once the front is across
        float speed = (state.FirstDistance - last) * side / (float)elapsed; // towards the line, over the whole track
        float minSpeed = settings.EarlyEndMinSpeedRatio * box.Height;
        float position = settings.Line.Project(box.BottomCenter);
        if (frontBefore > settings.EarlyEndPixels || speed < minSpeed || speed * elapsed < 0.5f * box.Width || MathF.Abs(state.VelocityX) < minSpeed
            || MathF.Sign(settings.Line.SignedDistance(new Point2(box.BottomCenter.X + state.VelocityX, box.Bottom)) - last) == side
            || position < -settings.SegmentMargin || position > 1 + settings.SegmentMargin)
        {
            return;
        }

        state.Crossing = new Crossing(-side, state.LastTimestamp + TimeSpan.FromSeconds(MathF.Abs(last) / speed), position);
        state.LateStart = true;
        state.EarlyEnd = true;
    }

    /// <summary>Looks for the vehicle each track directly follows and confirms rigid couplings.</summary>
    private void UpdateCouplings(IReadOnlyList<TrackedObject> active, DateTimeOffset timestamp)
    {
        foreach (TrackedObject follower in active)
        {
            TrackState followerState = _tracks[follower.TrackId];
            if (followerState.LeaderId is int confirmedLeader)
            {
                RecheckCoupling(follower, followerState, confirmedLeader, active, timestamp);
                continue;
            }

            if (IsTwoWheeler(followerState.LeadingClass))
            {
                continue;
            }

            (int LeaderId, float Gap, float Scale)? best = null;
            foreach (TrackedObject leader in active)
            {
                TrackState leaderState = _tracks[leader.TrackId];
                if (leader.TrackId != follower.TrackId
                    && leaderState.LeaderId != follower.TrackId
                    && !IsTwoWheeler(leaderState.LeadingClass)
                    && CouplingGap(follower.Box, followerState.VelocityX, leader.Box, leaderState.VelocityX) is float gap
                    && (best is null || gap < best.Value.Gap))
                {
                    best = (leader.TrackId, gap, MathF.Max(follower.Box.Height, leader.Box.Height));
                }
            }

            if (best is { } b)
            {
                followerState.Couple(b.LeaderId, b.Gap, b.Scale, timestamp, _trailers);
            }
        }
    }

    /// <summary>
    /// Releases a confirmed trailer whose gap to its towing vehicle no longer fits for longer than the allowed
    /// interruption, as long as the towing vehicle has not been counted (two cars that only drove alike for a while).
    /// A towing vehicle that has left the picture is no reason: its trailer follows it out.
    /// </summary>
    private void RecheckCoupling(TrackedObject follower, TrackState followerState, int leaderId, IReadOnlyList<TrackedObject> active, DateTimeOffset timestamp)
    {
        TrackedObject? leader = active.FirstOrDefault(a => a.TrackId == leaderId);
        if (leader is null || !_tracks.TryGetValue(leaderId, out TrackState? leaderState) || leaderState.Emitted)
        {
            return;
        }

        // The class vote can turn while the tracks are coupled: a two-wheeler is never a trailer.
        if (IsTwoWheeler(followerState.LeadingClass) || IsTwoWheeler(leaderState.LeadingClass))
        {
            followerState.Release();
            return;
        }

        float scale = MathF.Max(follower.Box.Height, leader.Box.Height);
        float? gap = CouplingGap(follower.Box, followerState.VelocityX, leader.Box, leaderState.VelocityX);
        followerState.Recheck(gap, scale, timestamp, _trailers);
    }

    /// <summary>Horizontal gap if <paramref name="follower"/> moves directly behind <paramref name="leader"/>, else null.</summary>
    private float? CouplingGap(BoundingBox follower, float followerVelocity, BoundingBox leader, float leaderVelocity)
    {
        float scale = MathF.Max(follower.Height, leader.Height);
        float minSpeed = _trailers.MinSpeedRatio * scale;
        if (MathF.Abs(followerVelocity) < minSpeed || MathF.Abs(leaderVelocity) < minSpeed
            || MathF.Sign(followerVelocity) != MathF.Sign(leaderVelocity)
            || MathF.Abs(follower.Bottom - leader.Bottom) > _trailers.LaneToleranceRatio * scale)
        {
            return null;
        }

        bool movingRight = leaderVelocity > 0;
        if (movingRight ? follower.Center.X >= leader.Center.X : follower.Center.X <= leader.Center.X)
        {
            return null; // not behind
        }

        float gap = movingRight ? leader.Left - follower.Right : follower.Left - leader.Right;
        float maxOverlap = _trailers.MaxOverlapRatio * MathF.Min(follower.Width, leader.Width);
        return gap >= -maxOverlap && gap <= _trailers.MaxGapRatio * scale ? gap : null;
    }

    private readonly record struct Crossing(int Side, DateTimeOffset At, float LinePosition)
    {
        // Moving onto the right-hand (positive) side means direction A.
        public TravelDirection Direction => Side > 0 ? TravelDirection.A : TravelDirection.B;
    }

    private sealed class TrackState(int trackId)
    {
        private const float VelocitySmoothing = 0.3f;
        private const double MaxSpeedSampleGapSeconds = 0.5;

        private readonly Dictionary<VehicleClass, float> _votes = [];
        private readonly List<(VehicleClass Class, float Confidence, float Width)> _frameVotes = [];
        private readonly List<(DateTimeOffset At, BoundingBox Box, float LinePosition, float Distance, long? Capture)> _speedSamples = [];
        private float? _lastX;
        private DateTimeOffset _lastXAt;
        private int? _candidateLeader;
        private DateTimeOffset _coupledSince;
        private DateTimeOffset _lastCoupledAt;
        private float _minGap;
        private float _maxGap;
        private Point2? _anchor;
        private DateTimeOffset _anchorAt;
        private Point2? _restingAt;
        private DateTimeOffset _restingSince;
        private bool _rests;
        private int _votesAtRest;

        private readonly Dictionary<int, int> _insideFrames = [];

        public int TrackId => trackId;

        public bool Emitted { get; private set; }

        /// <summary>The track in whose box this one lay most often, with the number of frames (ADR-0072).</summary>
        public (int TrackId, int Frames)? Carrier
        {
            get
            {
                if (_insideFrames.Count == 0)
                {
                    return null;
                }

                KeyValuePair<int, int> best = _insideFrames.MaxBy(f => f.Value);
                return (best.Key, best.Value);
            }
        }

        public void NoteInside(int otherTrackId) => _insideFrames[otherTrackId] = _insideFrames.GetValueOrDefault(otherTrackId) + 1;

        /// <summary>Ends the track's part in counting without a passage.</summary>
        public void Drop() => Emitted = true;

        public int Frames { get; set; }

        public float? LastDistance { get; set; }

        public DateTimeOffset LastTimestamp { get; set; }

        public DateTimeOffset FirstTimestamp { get; set; }

        public float FirstDistance { get; set; }

        public DateTimeOffset? LastSignChangeAt { get; set; }

        public int? EstablishedSide { get; set; }

        public Crossing? Crossing { get; set; }

        /// <summary>True once it is decided whether the track counts as a late start (ADR-0065).</summary>
        public bool LateStartDecided { get; set; }

        /// <summary>True if the crossing was not seen but concluded from a start beyond the line.</summary>
        public bool LateStart { get; set; }

        /// <summary>True if the track ended at the line and the crossing was concluded from its speed (ADR-0074).</summary>
        public bool EarlyEnd { get; set; }

        /// <summary>True if the track stood for a while before it moved (a parked or waiting vehicle, a fixed false detection).</summary>
        public bool Stood { get; set; }

        /// <summary>Widest box of the track.</summary>
        public float WidestWidth { get; set; }

        /// <summary>True if the track has been standing on one point in its last frame.</summary>
        public bool RestsNow { get; set; }

        /// <summary>
        /// True if the track stood before its point changed sides, and stands at its end less than
        /// <paramref name="ratio"/> widths of its widest box from where it stood then: it has not driven through,
        /// whatever its point did in between (ADR-0075).
        /// </summary>
        public bool EndedWhereItStood(float ratio) =>
            RestsNow && StoodBeforeCrossingAt is Point2 first && MathF.Abs(LastBox.BottomCenter.X - first.X) < ratio * WidestWidth;

        /// <summary>Where the track first stood while its point had not changed sides yet.</summary>
        public Point2? StoodBeforeCrossingAt { get; set; }

        /// <summary>Box of the last frame.</summary>
        public BoundingBox LastBox { get; set; }

        /// <summary>Smoothed horizontal speed of the bottom-center point in pixels per second.</summary>
        public float VelocityX { get; private set; }

        /// <summary>Towing vehicle once the coupling is confirmed; the track is then a trailer.</summary>
        public int? LeaderId { get; private set; }

        public bool IsTrailer => LeaderId is not null;

        /// <summary>How far the track currently is beyond the line, measured towards the side it crossed to.</summary>
        public float DistanceBeyondLine => Crossing is { } c && LastDistance is float d ? d * c.Side : 0;

        /// <summary>False if the vehicle crossed but then backed up and left on its original side.</summary>
        public bool EndedOnFarSide => Crossing is { } c && EstablishedSide == c.Side;

        public void Vote(VehicleClass vehicleClass, float confidence, float width)
        {
            _votes[vehicleClass] = _votes.GetValueOrDefault(vehicleClass) + confidence;
            _frameVotes.Add((vehicleClass, confidence, width));
        }

        /// <summary>The class currently winning the vote.</summary>
        public VehicleClass LeadingClass => _votes.Count == 0 ? VehicleClass.Unknown : _votes.MaxBy(v => v.Value).Key;

        /// <summary>
        /// The class a passage would be stored with now: the winner of the same vote <see cref="Emit"/> uses, which
        /// is weighted by box width when <paramref name="weighByWidth"/> is set and can differ from
        /// <see cref="LeadingClass"/>.
        /// </summary>
        public VehicleClass FinalClass(bool weighByWidth)
        {
            Dictionary<VehicleClass, float> votes = ClassVotes(weighByWidth);
            return votes.Count == 0 ? VehicleClass.Unknown : votes.MaxBy(v => v.Value).Key;
        }

        private Dictionary<VehicleClass, float> ClassVotes(bool weighByWidth)
        {
            if (!weighByWidth || _frameVotes.Count == 0)
            {
                return _votes;
            }

            float widest = _frameVotes.Max(v => v.Width);
            return _frameVotes.GroupBy(v => v.Class).ToDictionary(g => g.Key, g => g.Sum(v => v.Confidence * v.Width / widest));
        }

        public void Release()
        {
            LeaderId = null;
            _candidateLeader = null;
        }

        public void UpdateVelocity(float x, DateTimeOffset timestamp)
        {
            if (_lastX is float lastX && timestamp > _lastXAt)
            {
                float velocity = (x - lastX) / (float)(timestamp - _lastXAt).TotalSeconds;
                VelocityX = Frames <= 2 ? velocity : VelocityX + (VelocitySmoothing * (velocity - VelocityX));
            }

            _lastX = x;
            _lastXAt = timestamp;
        }

        /// <summary>
        /// True if the point leaves the radius around where it stood for at least <paramref name="standingSeconds"/>;
        /// the votes and speed samples gathered while standing are then dropped.
        /// </summary>
        public bool MovesOffAfterStanding(Point2 point, float radius, DateTimeOffset timestamp, float standingSeconds)
        {
            if (_anchor is not Point2 anchor)
            {
                (_anchor, _anchorAt) = (point, timestamp);
                return false;
            }

            float dx = point.X - anchor.X;
            float dy = point.Y - anchor.Y;
            if ((dx * dx) + (dy * dy) <= radius * radius)
            {
                return false;
            }

            bool stood = (timestamp - _anchorAt).TotalSeconds >= standingSeconds;
            (_anchor, _anchorAt) = (point, timestamp);
            if (stood)
            {
                _votes.Clear();
                _frameVotes.Clear();
                _speedSamples.Clear();
            }

            return stood;
        }

        /// <summary>
        /// True once the point has stayed within <paramref name="radius"/> of where it came to rest for
        /// <paramref name="seconds"/>. The votes gathered since it came to rest are dropped then, unless they are
        /// all the track has.
        /// </summary>
        public bool Rests(Point2 point, float radius, DateTimeOffset timestamp, float seconds)
        {
            if (_restingAt is Point2 resting)
            {
                float dx = point.X - resting.X;
                float dy = point.Y - resting.Y;
                if ((dx * dx) + (dy * dy) <= radius * radius)
                {
                    if (!_rests && (timestamp - _restingSince).TotalSeconds >= seconds)
                    {
                        _rests = true;
                        int keep = Math.Min(_votesAtRest, _frameVotes.Count);
                        if (keep > 0)
                        {
                            _frameVotes.RemoveRange(keep, _frameVotes.Count - keep);
                            _votes.Clear();
                            foreach ((VehicleClass vehicleClass, float confidence, _) in _frameVotes)
                            {
                                _votes[vehicleClass] = _votes.GetValueOrDefault(vehicleClass) + confidence;
                            }
                        }
                    }

                    return _rests;
                }
            }

            (_restingAt, _restingSince, _rests, _votesAtRest) = (point, timestamp, false, _frameVotes.Count);
            return false;
        }

        public void AddSpeedSample(DateTimeOffset timestamp, BoundingBox box, float linePosition, float distance, long? capture) =>
            _speedSamples.Add((timestamp, box, linePosition, distance, capture));

        public void Couple(int leaderId, float gap, float scale, DateTimeOffset timestamp, TrailerSettings trailers)
        {
            _minGap = MathF.Min(_minGap, gap);
            _maxGap = MathF.Max(_maxGap, gap);

            // A new leader, the gap changes (two independent vehicles), or the coupling was interrupted for longer
            // than a missed detection: start over from this frame, so separate phases never add up.
            if (_candidateLeader != leaderId
                || _maxGap - _minGap > trailers.MaxGapVariationRatio * scale
                || (timestamp - _lastCoupledAt).TotalSeconds > trailers.MaxInterruptionSeconds)
            {
                _candidateLeader = leaderId;
                _coupledSince = timestamp;
                _minGap = _maxGap = gap;
            }

            _lastCoupledAt = timestamp;
            if ((timestamp - _coupledSince).TotalSeconds >= trailers.MinCoupledSeconds)
            {
                LeaderId = leaderId;
            }
        }

        /// <summary>
        /// Checks a confirmed coupling. The trailer is released only after the gap has not fitted for as long as it
        /// took to confirm the coupling, so a few jittery boxes never make a real trailer count as a vehicle.
        /// </summary>
        public void Recheck(float? gap, float scale, DateTimeOffset timestamp, TrailerSettings trailers)
        {
            bool fits = gap is float g
                && MathF.Max(_maxGap, g) - MathF.Min(_minGap, g) <= trailers.MaxGapVariationRatio * scale;
            if (fits)
            {
                _lastCoupledAt = timestamp;
                return;
            }

            if ((timestamp - _lastCoupledAt).TotalSeconds > trailers.MinCoupledSeconds)
            {
                LeaderId = null;
                _candidateLeader = null;
            }
        }

        public UncountedTrack ToUncounted(UncountedReason reason) =>
            new(trackId, LeadingClass, Frames, FirstTimestamp, LastTimestamp, FirstDistance, LastDistance ?? 0, reason);

        public VehiclePassageEvent Emit(int trailers, SpeedSettings? speed, bool weighByWidth, double? normalCaptureRate)
        {
            Emitted = true;
            Crossing crossing = Crossing!.Value;

            Dictionary<VehicleClass, float> votes = ClassVotes(weighByWidth);
            VehicleClass winner = VehicleClass.Unknown;
            float? share = null;
            float total = votes.Values.Sum();
            if (total > 0)
            {
                KeyValuePair<VehicleClass, float> best = votes.MaxBy(v => v.Value);
                winner = best.Key;
                share = best.Value / total;
            }

            float? kmh = null;
            float? meanKmh = null;
            float? captureRatio = null;
            bool discarded = false;
            List<SpeedSample> used = [];
            if (speed is not null && _speedSamples.Count > 0)
            {
                DateTimeOffset first = _speedSamples[0].At;
                List<SpeedSample> samples = [.. _speedSamples.Select(s => new SpeedSample(
                    (s.At - first).TotalSeconds, s.Box.BottomCenter.X, s.LinePosition, s.Distance,
                    s.Box.Left, s.Box.Left + s.Box.Width, s.Box.Top, s.Box.Top + s.Box.Height, s.Capture))];
                kmh = speed.Estimate(samples, winner);
                meanKmh = speed.MeanSpeed(samples, winner);
                used = speed.InZone(samples);
                captureRatio = SpeedSettings.CaptureRateRatio(used, normalCaptureRate);
                if (kmh is not null && speed.CaptureRateDeviates(captureRatio))
                {
                    kmh = null; // the frame timestamps do not match the moments shown (ADR-0063)
                    discarded = true;
                }

                // Positions before and after a stretch in which the vehicle was not detected (glare at the line,
                // ADR-0073) come from different parts of its box; a speed across that gap is not reliable.
                if (kmh is not null && used.Zip(used.Skip(1), (a, b) => b.Seconds - a.Seconds).Any(gap => gap > MaxSpeedSampleGapSeconds))
                {
                    kmh = null;
                    discarded = true;
                }
            }

            var observation = new TrackObservation(
                used.Count,
                used.Count > 1 ? used[^1].Seconds - used[0].Seconds : 0,
                (LastTimestamp - FirstTimestamp).TotalSeconds,
                FirstDistance,
                LastDistance ?? 0,
                meanKmh,
                captureRatio,
                discarded,
                LateStart);
            return new VehiclePassageEvent(
                crossing.At, crossing.Direction, winner, share, kmh, trackId, Frames, crossing.LinePosition, trailers, observation);
        }
    }
}
