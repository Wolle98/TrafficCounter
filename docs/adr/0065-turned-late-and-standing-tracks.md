# ADR-0065: Turned tracks, late tracks and standing tracks

- **Status:** accepted, extended by [ADR-0069](0069-standing-gate-on-by-default.md) (standing gate on by default)
- **Date:** 2026-11-13
- **Stage:** 1

## Context

A track is counted once, when it crosses the counting line (ADR-0009). In a hand-counted hour of a rainy night with 233 vehicles the own model counted 217 right, missed 15 and counted 3 too many (91.9 %). The trace of that hour shows that 10 of the 15 misses are not missing detections but tracks that end up on the wrong vehicle or start too late:

1. **A track is taken over by another vehicle and comes back.** A vehicle leaves the image at the edge while one enters there in the other direction; both boxes are cut off at the edge and overlap, and the leaving vehicle's track continues on the entering one. Or the track of a vehicle parked at the roadside is taken along by a vehicle driving past. Either way the track crosses the line a second time, which is not counted. 5 misses.
2. **A fast vehicle is detected only beyond the line.** In rain at night the detector misses some vehicles for about 1.5 s in one third of the image (confidence 0.13–0.38) and finds them when they are already past the line. Their track starts 9–88 px beyond the line and never crosses it. 5 misses.
3. **A standing vehicle's track is taken along** by a vehicle driving past it. This is one of the causes of (1); it also leaves the passing vehicle with the standing vehicle's history (ADR-0052 repairs the class votes and the speed, not the track).

The remaining 5 misses are two-wheelers without detections; they need a better model and are not part of this decision.

The road also has vehicles that really turn around or manoeuvre across the line. ADR-0009 deliberately counted them once. The operator has decided that every crossing counts: the line counts crossings, and a vehicle that drives in and out again has passed twice.

## Options considered

For tracks that come back (1):

1. **Split a track that turns around** in the tracker: the part after the turn continues under a new id and is counted on its own.
2. **Direction consistency in the association cost**, as in OC-SORT (Cao et al. 2023, observation-centric momentum). It keeps a track from being taken over in the first place. At the image edge the direction from a few cut-off boxes is noisy, and the take-over shows only over the following frames, which is what (1) measures. It does not count real turns either.
3. **Count a second crossing of the same track** in the counting engine. The class votes and speed samples of two vehicles would be mixed in one track.

For vehicles detected late (2):

4. **Count a track that starts just beyond the line and drives away from it.**
5. **Lower the thresholds for new tracks further**, so that the weak detections before the line start a track. ADR-0028 already lowered them at night as far as ghost tracks allow.
6. **Only a better model.** Needed anyway and in training; it does not help the vehicles the next model still misses.

For standing vehicles (3):

7. **A standing track only takes detections lying on its last box.**
8. **Freeze the track of a parked vehicle** once it has stood for minutes (parked vehicles stand for a quarter of an hour or more, waiting ones for two minutes at most). Built and measured: the track of a standing vehicle never lives that long, because it ends with every pause of the motion gate; a memory of standing places that hands the time on did not hold either, because in rain at night the parked vehicle is detected in only 43 % of the images, with gaps of up to 10 s. A shorter time freezes vehicles waiting in the lane.
9. **Ignore zones on the parking places** (ADR-0025). They are not allowed on the road between the kerbs, which is where vehicles park here.

## Decision

We choose options 1 and 4; both are on by default. Option 7 is built as a switch and stays off until it shows a gain. Each rule is a setting that is off at zero.

**Reversal split** (`TrackerSettings.ReversalSplitRatio`, 0.75). A track that has travelled at least one box width in one direction (`ReversalEstablishRatio`) and then comes back by 0.75 widths of its widest box ends there; the tracker reports the old id as removed and continues the track under a new id with a fresh history. The counting engine sees a new vehicle that can cross the line. This also counts a vehicle that really turns around at every crossing, which replaces the consequence of ADR-0009 that turning manoeuvres are counted once. A take-over and a real turn cannot be told apart by time: tracks taken along from a parked vehicle stand for 4–7 s before they come back, longer than a manoeuvring van.

**Late start** (`CountingSettings.LateStartPixels`, `Site:LateStartFraction` 0.08 of the image width). A track whose first position is at most that far beyond the line, and which 0.3 s later (`LateStartSeconds`) has driven away from the line at 2 box heights per second or more (`LateStartMinSpeedRatio`), is counted. The crossing time is extrapolated back to the line with that speed; the passage is marked (`TrackObservation.LateStart`). A track that stood before it moved off is not counted this way, nor one that starts slowly: a vehicle pulling out of a parking place has not crossed the line. A passage from a late start and any other passage in the same direction within 0.5 s (`LateStartDuplicateSeconds`) are one vehicle, whichever is emitted first: such a track is often a second track on a vehicle that has one already (the front of a bus, the headlight cone ahead of a car), and its box says little about the lane, so the lane tolerance of the ordinary duplicate rule does not apply.

**Standing gate** (`TrackerSettings.StandingGateAfter`, tried with 2 s). A track whose observed box centre has stayed within 0.25 box heights of one point (`StandingRadiusRatio`) for that long only takes detections whose box overlaps its last observed box with an IoU of at least 0.5 (`StandingMinIoU`), in both association steps and in stitching. A vehicle driving past gets its own track. A standing vehicle that moves off shifts its box only slightly from frame to frame and keeps its track; one that is half hidden for a moment loses the detections of those frames and continues afterwards. No standing time has to be carried from track to track. In the rainy night hour it kept 948 detections off standing tracks and left the count unchanged: what a track taken along costs is already recovered by the other two rules, and after a pause of the motion gate the standing vehicle's track is often younger than 2 s when the next vehicle arrives. A vehicle that waited and moves off while hidden by oncoming traffic is no longer found again by stitching, which may cost counts; that is why the rule is not switched on without a gain.

Measured with the own model, 15 frames per second and the motion gate:

| | right | missed | extra | accuracy |
|---|---|---|---|---|
| Rainy night hour (233 vehicles), before | 217 | 15 | 3 | 91.9 % |
| with the reversal split | 222 | 10 | 3 | 94.1 % |
| with the late start as well | 227 | 5 | 3 | 96.2 % |
| with the standing gate as well | 227 | 5 | 3 | 96.2 % |
| All 49 videos (3,734 vehicles), before | 3,654 | 76 | 32 | 97.03 % |
| with the reversal split | 3,665 | 65 | 33 | 97.29 % |
| with the late start as well | 3,679 | 51 | 34 | 97.64 % |
| The 34 day videos (2,138 vehicles), before | 2,108 | 29 | 19 | 97.73 % |
| with both rules | 2,114 | 23 | 20 | 97.96 % |
| The 46 videos the model was not trained on (3,358 vehicles), before | 3,305 | 51 | 29 | 97.6 % |
| with both rules | 3,319 | 37 | 31 | 97.9 % |

Over all videos the split recovers eleven vehicles in six videos; the 34 day videos change by one vehicle (recovered). The one new extra is a van that drives across the line, stops for two seconds and drives back, counted twice as decided above; the hand count has it once.

The late start recovers fourteen more vehicles in ten videos, five of them by day: the five cars of the rainy night hour and nine two-wheelers (six bicycles, two e-scooters, a motorcycle), which the detector often finds late. It adds one extra: a kick scooter on the pavement, detected as an e-scooter only beyond the line. The hand count leaves it out; it would have been counted before as well, had it been detected a few frames earlier. No vehicle is counted twice because of the late start.

## Consequences

- Positive: vehicles lost to a track that turned or started late are counted; in the rainy night hour all remaining misses are two-wheelers without detections. The tracker has no notion of parked vehicles and needs no parking places drawn.
- Negative / risks: a late start has few positions near the line, so its speed is often missing, and its crossing time is extrapolated (error below 0.1 s at the measured starts). Two vehicles in the same direction within 0.5 s of which one is a late start are counted once; in one lane vehicles cannot follow that closely, a cyclist beside a car can. A vehicle that manoeuvres across the line is counted at every crossing, which differs from hand counts made so far.
- Follow-up work: the run over all videos with the standing gate; it is switched on only if it adds counts, which needs a decision of its own. Count late starts per day from the service log. The three extras left in the rainy night hour are second passages of a vehicle 0.3–0.7 s from its first, outside the ordinary duplicate rule (0.4 s, same lane); the regression now lists the counted passage closest to each extra and matched passages that follow each other within a second, as the basis for widening that rule.
