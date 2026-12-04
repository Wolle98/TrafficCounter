# ADR-0067: The motion gate sees slow vehicles; standing vehicles do not vote

- **Status:** accepted
- **Date:** 2026-11-13
- **Stage:** 1
- **Extends:** [ADR-0029](0029-computing-load.md) (motion gate), [ADR-0052](0052-standing-vehicles-and-stops.md) (standing vehicles)

## Context

Among the motor vehicles the regression still misses, several are clearly visible in the image for many seconds. Traces of two of them show two faults that have nothing to do with the detector:

1. **A tipper creeping across the line at walking pace is not detected at all.** The motion gate (ADR-0029) compares each frame with the previous one. A vehicle moving 50 px per second moves 3 px per frame, at the gate's analysis width of 320 px half a pixel: too little to count as a change. The gate closes 1.5 s after the last faster movement, the detector runs only every 5 s, and no track forms. The slower a vehicle is, the less the gate sees of it.
2. **A tipper that crosses the line, stops 30 px beyond it and unloads is tracked the whole time, but never counted.** While it stands the detector takes the tipping body for a trailer in most frames. The class of a track is the vote over all its frames, so 20 s of standing outweigh 8 s of driving, and a track whose vote is trailer is never counted (ADR-0047). ADR-0052 already drops the votes of a vehicle that stood before it drove off; it did not cover a vehicle that stands after its crossing.

## Options considered

For the gate:

1. **Compare with a second, older frame as well.** Slow movement adds up over a second.
2. **A lower pixel threshold or a larger analysis width.** Both let sensor noise through, which is why they are where they are, and still have a speed below which nothing is seen.
3. **A background model** (running average). Sees anything that differs from the empty street, also a parked vehicle for as long as the model has not adapted, and needs tuning for light changes.

For the votes:

4. **Votes only while the track moves.**
5. **Weigh votes by box width only** (ADR-0057 does). The standing vehicle is as wide as the driving one.

## Decision

Options 1 and 4.

**Second comparison frame** (`Processing:MotionGate:ReferenceSeconds`, 1 s; 0 switches it off). The gate keeps a copy of the analysed frame that is renewed once it is that old, and reports motion if the current frame differs enough from the previous one or from that copy. A vehicle at 50 px per second differs from the copy by a strip 8 px wide at the analysis width, forty times the threshold of 0.2 % of the band. Light does not change within a second. After a vehicle has stopped, the copy still shows the street without it for up to a second, so the detector runs that much longer.

**No votes at rest.** A track whose point has stayed within a quarter of the box height (`StandingRadiusRatio`) for `StandingSeconds` (2 s) stops voting until it moves on, and the votes gathered since it came to rest are dropped, unless they are all the track has.

Measured with the own model and 15 frames per second. The second comparison frame alone, on five videos with slow vehicles (423 vehicles): 415 right, 7 missed and 2 extra instead of 413, 9 and 2. All rules together over the 49 reference videos (3,734 vehicles):

| | right | missed | extra | accuracy | detector runs on |
|---|---|---|---|---|---|
| before ADR-0065 | 3,654 | 76 | 32 | 97.03 % | |
| with ADR-0065 | 3,679 | 51 | 34 | 97.64 % | 30.2 % of the frames |
| with ADR-0066 and this decision as well | 3,685 | 45 | 25 | 98.03 % | 34.2 % |

Six more vehicles are counted and none is lost: the creeping tipper and four slow two-wheelers by the gate, the unloading tipper by the votes. Ten extras are gone, eight of them by ADR-0066. One is new: a pedestrian with a walker, taken for a bicycle at 3 km/h, whom the gate did not let through before.

The detector runs on 4 percentage points more frames overall. The increase is largest in the videos of a day with a construction site next to the line, where people and machines move slowly all the time (for example 45 → 82 %, 59 → 83 %), and smallest at night (10 → 11 %).

## Consequences

- Positive: vehicles that creep, manoeuvre or unload at the line are detected and counted. This holds for the live count as well, where the gate is always on.
- Negative / risks: more detector runs where something moves slowly: pedestrians, a construction site, swaying branches. That costs computing time, no accuracy; on the counting machine the load has to be watched after the change. Slow pedestrians now reach the detector more often, and some are taken for a two-wheeler (ADR-0048 and ADR-0050 drop slow e-scooters, nothing drops a slow bicycle yet). A standing vehicle the detector first takes for the wrong class keeps that class until it moves.
- Follow-up work: a rule for pedestrians taken for bicycles. A vehicle that crosses the line, stands beyond it and drives back is still counted at most once if it returns before the reversal split of ADR-0065 applies.
