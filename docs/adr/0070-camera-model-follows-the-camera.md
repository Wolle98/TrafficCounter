# ADR-0070: The camera model follows a turned camera in the calibrator

- **Status:** accepted
- **Date:** 2026-11-13
- **Stage:** 5
- **Extends:** [ADR-0056](0056-speed-from-camera-model-and-near-edges.md) (camera model), [ADR-0019](0019-camera-position-monitoring.md) (drift reference)

## Context

Speeds are measured on a camera model (ADR-0056): lens, position and orientation of the camera, and the road plane. The model is fitted with scripts from geodata and points read off an image. It is right for the image it was fitted in. If the camera is touched, or settles on its mount, every image point shows another piece of road and the speeds are off, until someone runs the scripts again. ADR-0056 left "fit the camera model in the calibrator instead of scripts" as follow-up work.

How much the camera moves was not known. The drift check (ADR-0019) reports shifts of some pixels, but whether they are real was open. Frames of the main camera's recordings, compared with its drift reference, now show: one and two days after the reference the image is 5–7 px off (a turn of 0.3°), two weeks later 16 px (0.9°, mostly a roll about the viewing direction). With that turn, speeds measured with the unchanged model are 1–2 % too high.

A camera on a mount turns; it does not change its place by more than centimetres, and its lens stays the same. Then every fixed point of the scene keeps its direction from the camera, and where a point was and where it is now in the image is all that is needed for the new orientation. No geodata, no distances.

## Options considered

1. **Fit the whole model in the calibrator**: mark control points, enter their coordinates, fit lens and pose. A large tool for something that is needed once per camera position, and the scripts do it.
2. **Follow the orientation from points the operator drags** onto their features in a new image. Works in any light, but needs the points to be stored beforehand and a steady hand.
3. **Follow the orientation from the drift reference.** The reference already holds the features of the static zones as they were when the calibration was saved, and the calibrator has the new image.
4. **Shift the principal point** by the measured shift, as the script export did so far. Right for a small pan or tilt, wrong for a roll, and it changes the lens instead of the pose.

## Decision

Option 3, with the model's road drawn into the calibrator's image as the check by eye.

**Finding the features again** (`DriftMonitor.Matches`). The drift check asks each reference feature for its one clearly best counterpart in the whole image; among similar windows and bricks, and in other light, few have one. For following, each feature names its four most similar counterparts within the distance a camera on its mount can move it (4 % of the image width). The movement most features can agree on is taken (votes in cells of 4 px), then each feature's most similar counterpart within 12 px of that movement. Without a movement that stands out there is no result.

**The new orientation** (`CameraRefitter.Rotation`, no OpenCV). Each pair gives the direction of a scene point (old position, old model) and its new image position. The rotation that puts the directions onto the new positions is fitted over the three components of the rotation vector; wrong pairs are sorted out by trying the rotation of two random pairs each and keeping the one most pairs agree with (within 3 px). Lens, camera position and road stay as fitted. There is no result with fewer than 15 agreeing pairs, with less than 40 % of the pairs agreeing, or if the agreeing pairs fit only to more than 2 px: then the camera has changed its place, or the image is another scene.

**In the calibrator.** If the configuration has a camera model and a drift reference exists:

- Saving (`s`) and `--drift-only true` turn the model with the camera before the reference is renewed, write the new orientation (`Site:Camera:Rotation`) and keep a copy of the configuration (`site.json.bak-<time>`). A movement below 0.5 px changes nothing. If the model cannot follow, the calibrator says so and keeps a copy of the old reference, so that a later attempt is possible.
- `--camera-check true` only reports: the turn, the shift at the image centre, how many points agree, and by how much speeds are off in each lane without following.
- The image shows the model's road in orange: both edges 20 m to each side, a tick every 5 m. It lies on the kerbs if model and camera fit together.
- `c` in the window or `--follow-camera false` leave the model as it is.

Model and drift reference belong together from then on: the reference holds the image the model is right for.

Measured:

| | |
|---|---|
| Synthetic image, camera turned by 0.7°, lens with distortion | road points within 0.7 px of the truth |
| Pairs with 0.4 px noise and 40 % wrong pairs | within 0.3 px |
| Camera moved by 0.6 m instead of turned | refused |
| Main camera, frame of a recording one day after the reference: model of the reference state followed to that frame, against the model fitted independently for that day | road points 1.1–1.6 px apart (4.3 px without following) |
| Same day, two frames | shift at the image centre equal within 0.5 px |
| Next day, five frames | equal within 1 px across and 3 px in height |
| Rainy day two weeks later, nine frames | turn 0.80–0.96°, shift equal within about 1 px across and 4 px in height |

The frames of the recordings hold only the lower three quarters of the image and are compressed; they show half of the static zones, and 20–60 of 1,400 reference features agree. A live image shows all zones.

## Consequences

- Positive: after the camera was touched, or when the drift check reports a shift, one run of the calibrator puts the speeds right again; no scripts, no geodata, nothing to click. The road overlay shows at a glance whether a model fits. The camera check tells whether a reported shift is real and what it costs.
- Negative / risks: it needs daylight and the same scene; features of a reference made in other light are found again only in part, and at night not at all. A camera that changed its place is not followed (the calibrator refuses), nor is a new lens or zoom. A wrong orientation from wrong pairs is unlikely with the limits above, not impossible; the overlay and the copy of the configuration are the safeguard. A drift reference that is older than the model must first be brought together with it: bring the model to the reference's state, or renew the reference with `--follow-camera false` while the camera still stands as it did for the model.
- Follow-up work: bring model and reference of the cameras in operation together and follow them. The drift check of the service still uses the weaker matching; with the one above it would report smaller movements reliably. Following in the service itself (drift compensation, ADR-0019) is not decided. A new model from geodata stays with the scripts.

## Addendum 2026-11-14: first use on a live image

The main camera's live image gives 350–390 pairs instead of the 30–90 of a recording's frame, of which 120–140 agree within 3 px. Two things showed that the frames of recordings had not:

- The share of agreeing pairs is lower (35 %), because with all zones in view more features have a similar neighbour within the 12 px. From 100 agreeing pairs on, their share is no longer asked for (`EnoughInliers`).
- With that many pairs, rotations a quarter of a degree apart each find their hundred pairs, and which one the random pairs hit changed from image to image (0.70° or 0.95°). The fit now ends with all pairs within 9 px pulling together, weighted 1 / (1 + (error / 3 px)²). Five images in a row then gave 0.78–0.82° and the same shift within 0.4 px. The limit for the remaining error is 2.2 px.

The camera had turned by 0.8° against its drift reference of two weeks before (image centre −9 / −8 px); a direct comparison of image patches between two recordings shows the same roll (left image edge 19 px, right edge 4 px the other way). The model of the reference's state was followed and put into operation; the drift check reads zero again with 248 instead of 16–48 matching features.

## Addendum 2026-11-14 (2): the overlay on a road that bends

The overlay draws the road's edges straight, at a constant distance across the road. The main camera's road bends: on the map the far edge leaves the straight line by 0.25 m at 8 m and 0.5 m at 16 m from the line, and the road narrows. The straight edges then lie up to 25 px beside the kerbs towards the image margins, and the overlay says "the model does not fit" about a model that does: with the map's edges projected through the model, both kerbs lie within 0–7 px of the image between 6 m to either side of the line.

The check by eye needs the real edges. `Site:Camera:RoadEdges` holds them, one line per edge as positions on the road in meters (along and across in turn, the far edge first); the calibrator draws these instead of the straight ones, and the 5 m ticks between the first and the last edge. They are for display only: speeds are distances along the road axis, and a bend of this size changes them by about 0.1 %.
