# ADR-0072: A two-wheeler track on a motor vehicle is a part of it

- **Status:** accepted
- **Date:** 2026-11-15
- **Stage:** 1
- **Extends:** [ADR-0066](0066-second-tracks-of-one-motor-vehicle.md) (second tracks of one motor vehicle)

## Context

ADR-0066 drops a second motor-vehicle passage within 0.9 s of another one and leaves two-wheelers alone, because real cyclists ride that close to cars. It names the case that stays open: a part of a vehicle that the detector takes for a two-wheeler.

Two such cases occurred in one hour:

- The sprayer boom at the front of a tractor was detected as a bicycle and got a track of its own. Its box lay inside the tractor's box, with the same lower edge, in six of its eight frames. Both were counted.
- A car was not detected for a second at the line; meanwhile a piece of it was taken for a bicycle for four frames (0.22 s) and counted. Once the car's own track survives such a gap (ADR-0073), the car is counted too.

## Options considered

1. **Extend the duplicate time of ADR-0066 to two-wheelers.** Loses cyclists riding beside or close behind a car; the hand counts hold 21 such pairs.
2. **Drop detections inside the box of a confirmed track in the tracker.** A cyclist in front of a van on the far lane lies inside its box as well.
3. **Decide by where the track stood.** A cyclist beside a car stands on another ground line in the image; a part of a vehicle stands on the vehicle's own.

## Decision

Option 3, in the counting engine, switched by `Site:PartOfVehicleShare` (0.5; 0: off). A track whose class is a two-wheeler is not counted if

- its box lay inside the box of one motor-vehicle track, with the lower edges no more than a tenth of that box's height apart, in at least this share of its frames and in at least `MinTrackFrames` of them, and that motor vehicle has crossed the line as well; or
- the track is shorter than 0.5 s and a motor vehicle crossed in the same direction within 0.5 s of it.

If the motor vehicle itself is never counted, the track of the part stays: no vehicle is lost.

## Consequences

- Positive: the boom and the piece of the car are no longer counted; the count of that hour is right on both cameras. No two-wheeler of the hand counts was lost (figures in ADR-0075).
- Negative / risks: a cyclist tracked for less than half a second who crosses within half a second of a motor vehicle in the same direction is not counted. A two-wheeler carried on a vehicle is not counted, which is intended.
- Follow-up work: none.
