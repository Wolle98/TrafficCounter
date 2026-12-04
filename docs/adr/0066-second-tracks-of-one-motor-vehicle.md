# ADR-0066: Second tracks of one motor vehicle

- **Status:** accepted
- **Date:** 2026-11-13
- **Stage:** 1
- **Extends:** [ADR-0046](0046-two-wheelers-and-split-tracks.md) (split tracks)

## Context

With the rules of ADR-0065 the regression over 49 reference videos (3,734 vehicles) counts 34 passages too many. For each of them the regression now lists the counted passage closest to it. Eight are a second passage of a motor vehicle 0.3–0.8 s from a counted one in the same direction: a part of a van or a bus with a track of its own, the light ahead of a car at night, or the track of a standing vehicle that jumps onto the vehicle driving past.

ADR-0046 drops a second motor-vehicle passage only within 0.4 s and at the same position along the line (0.08). The eight are further apart in time or cross at another position: the box of a part or of a light cone says little about the lane.

The hand counts show how close real vehicles get. Of all matched passages, 21 pairs follow each other within a second in one direction, and every one of them has a two-wheeler in it: cyclists riding together, or a two-wheeler beside a car. Two motor vehicles in one direction within a second do not occur once.

Looking for the reason why one of the eight was not dropped by a first version of the rule showed a fault in the existing check: the counting engine forgot counted passages as soon as a later passage was emitted. A track that stops just beyond the line is emitted only when it ends, long after the vehicles that crossed after it, and then no longer found the passage it duplicates. This affected the rule of ADR-0046 and the one for late starts (ADR-0065) as well.

## Options considered

1. **A wider time for motor vehicles, at any position along the line.**
2. **Suppress the second track in the tracker**, for example by dropping a detection that lies inside the box of a confirmed track. The parts and light cones overlap the vehicle's box only partly, and a track that jumped from a standing vehicle is not a second detection at all.
3. **Leave it**: the eight are 0.2 % of the vehicles, but a quarter of the extras.

## Decision

Option 1. A motor-vehicle passage within `CountingSettings.DuplicateAnyPositionSeconds` (`Site:DuplicateSeconds`, 0.9 s) of another motor-vehicle passage in the same direction is the same vehicle and is not counted again, wherever the two cross the line. The road has one lane per direction; at 30 km/h, 0.9 s are 7.5 m from front to front, a gap of about 3 m between two cars. Two-wheelers stay exempt, as in ADR-0046. The rule of ADR-0046 remains for sites that switch this one off (0).

The counting engine keeps every counted passage that a crossing still waiting to be emitted may have to be compared with, so the order in which passages are emitted no longer matters.

Measured with the own model, 15 frames per second and the motion gate, on the six videos that hold the eight passages (785 vehicles):

| | right | missed | extra |
|---|---|---|---|
| with the rules of ADR-0065 | 773 | 10 | 18 |
| with the wider time as well | 773 | 10 | 10 |

All eight are gone and no vehicle is lost. The rainy night hour of ADR-0065 (233 vehicles) is at 227 right, 5 missed and none extra, 97.4 % (91.9 % before both decisions).

## Consequences

- Positive: a quarter of the extra passages is gone. Passages are compared correctly whatever the order of their emission.
- Negative / risks: two motor vehicles following each other within 0.9 s in one direction are counted once. This did not occur in 3,734 hand-counted vehicles, but it is possible when a vehicle tailgates. Of the two passages the one emitted first is kept; its class may be that of the part (a bus for the front of a van). A second track that the detector takes for a two-wheeler (one case: a van and a "bicycle" 0.2 s apart) is still counted, since real two-wheelers ride that close to cars.
- Follow-up work: a cyclist with two tracks (one case) needs a rule of its own. The run over all videos, made together with ADR-0067, confirms the eight and shows no vehicle lost; its figures are in ADR-0067.
