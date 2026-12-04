namespace TrafficCounter.Tracking;

/// <summary>Parameters of <see cref="ByteTracker"/>. Defaults follow ByteTrack, adapted per ADR-0020.</summary>
public sealed record TrackerSettings
{
    /// <summary>Detections at or above this confidence are "high" (first association, may start tracks).</summary>
    public float HighConfidence { get; init; } = 0.5f;

    /// <summary>Detections below this are ignored; between low and high they only continue existing tracks.</summary>
    public float LowConfidence { get; init; } = 0.1f;

    /// <summary>Minimum confidence for a detection to start a new track.</summary>
    public float NewTrackConfidence { get; init; } = 0.6f;

    /// <summary>
    /// <see cref="HighConfidence"/> at night (ADR-0028). In the dark the model sees vehicles mostly by their lights
    /// and stays unsure until they are past the line; the day thresholds then start the track too late.
    /// </summary>
    public float NightHighConfidence { get; init; } = 0.2f;

    /// <summary><see cref="NewTrackConfidence"/> at night (ADR-0028).</summary>
    public float NightNewTrackConfidence { get; init; } = 0.25f;

    /// <summary>Uses the night thresholds also at dusk (civil twilight); off: dusk keeps the day values (ADR-0049).</summary>
    public bool NightThresholdsAtDusk { get; init; } = true;

    /// <summary>
    /// Lower <see cref="HighConfidence"/> for bicycles, e-scooters and motorcycles: models see cyclists and e-scooters
    /// from the side often with only 0.3–0.5 (ADR-0052). Null: same as for all classes.
    /// </summary>
    public float? TwoWheelerHighConfidence { get; init; } = 0.3f;

    /// <summary>Lower <see cref="NewTrackConfidence"/> for bicycles, e-scooters and motorcycles; null: same as for all.</summary>
    public float? TwoWheelerNewTrackConfidence { get; init; } = 0.35f;

    /// <summary>Maximum 1 - IoU for the first association (high detections vs. confirmed tracks).</summary>
    public double FirstMatchMaxCost { get; init; } = 0.8;

    /// <summary>Maximum 1 - IoU for the second association (low detections vs. tracks still tracked).</summary>
    public double SecondMatchMaxCost { get; init; } = 0.5;

    /// <summary>Maximum 1 - IoU for confirming a tentative track with its second detection.</summary>
    public double TentativeMatchMaxCost { get; init; } = 0.7;

    /// <summary>
    /// Stitching: maximum distance between a detection and the path of a lost track (from its last observed
    /// position to its predicted one), in box sizes.
    /// </summary>
    public double StitchMaxDistance { get; init; } = 0.75;

    /// <summary>
    /// Stitching: besides the filter prediction, the path is also extended forward along the track's average
    /// velocity of the last seconds, by this many times the distance it would have covered during the gap. Covers
    /// vehicles that accelerate or cross while hidden; the average ignores the misleading last frames in which the
    /// box shrank behind the occluder.
    /// </summary>
    public double StitchForwardFactor { get; init; } = 2.0;

    /// <summary>
    /// Stitching: a lost track whose last box was within this many box widths of the left or right image edge,
    /// moving towards it, has left the image and is not stitched to a vehicle entering there.
    /// </summary>
    public double StitchEdgeMargin { get; init; } = 0.25;

    /// <summary>Stitching: allowed ratio between detection and track box height (partial occlusion changes it).</summary>
    public double StitchMaxSizeRatio { get; init; } = 2.5;

    /// <summary>
    /// Stitching: a detection whose rear edge (against the track's direction of travel) lies further behind the rear
    /// edge of the track's last box than this many typical box widths is not that vehicle: a vehicle does not grow
    /// backwards. Keeps a lost track from jumping onto a much wider false detection around it (ADR-0071). Zero: off.
    /// </summary>
    public double StitchMaxBackward { get; init; } = 0.25;

    /// <summary>How long a fast track may stay lost before it is removed.</summary>
    public TimeSpan LostTimeoutMoving { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a fast track may stay lost while it must still be in the image: carried on at its average velocity
    /// from where it was last seen, it has not reached the left or right edge yet (ADR-0073). A vehicle the detector
    /// loses in glare in the middle of the image is then found again beyond it. Not below
    /// <see cref="LostTimeoutMoving"/>, which applies once the vehicle may have left.
    /// </summary>
    public TimeSpan LostTimeoutInView { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long a slow or stationary track may stay lost (e.g. a waiting car hidden by oncoming traffic).</summary>
    public TimeSpan LostTimeoutStationary { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>Speed (box heights per second) below which a track counts as slow for the lost timeout.</summary>
    public double SlowSpeed { get; init; } = 1.0;

    /// <summary>
    /// A track that has stood this long on one point only takes detections lying on its last box
    /// (<see cref="StandingMinIoU"/>), so a vehicle driving past cannot take the track of a parked or waiting vehicle
    /// along (ADR-0065). A standing vehicle that moves off shifts its box only a little from frame to frame and keeps
    /// its track (ADR-0069). Zero: off.
    /// </summary>
    public TimeSpan StandingGateAfter { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Radius in box heights within which the observed box centre must stay to count as standing.</summary>
    public float StandingRadiusRatio { get; init; } = 0.25f;

    /// <summary>Minimum IoU between a detection and the last box of a standing track to count as that vehicle.</summary>
    public double StandingMinIoU { get; init; } = 0.5;

    /// <summary>
    /// A track that travelled at least <see cref="ReversalEstablishRatio"/> box widths in one direction and then
    /// comes back by this many box widths has been taken over by an oncoming vehicle: no vehicle turns around within
    /// a few frames. The track ends there and the part after the turn continues under a new id, so it is counted as
    /// a vehicle of its own (ADR-0065). Zero: off.
    /// </summary>
    public double ReversalSplitRatio { get; init; } = 0.75;

    /// <summary>Box widths a track must travel in one direction before a way back counts as a reversal.</summary>
    public double ReversalEstablishRatio { get; init; } = 1.0;
}
