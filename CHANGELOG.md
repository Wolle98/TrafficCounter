# Changelog

All programs share one version (ADR-0038). Format based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/) with a 0.x major while the project is in development.

## [Unreleased]

## [0.19.0] – 2026-11-15

### Added

- Calibrator: the camera model follows a turned camera (ADR-0070). When saving or with `--drift-only true` the new orientation is fitted from the features of the drift reference found again in the current image and written to `Site:Camera:Rotation`; a copy of the configuration is kept. `--camera-check true` only reports the turn and by how much speeds are off without following; `--follow-camera false` or `c` in the window leave the model as it is. The image shows the model's road in orange.
- Calibrator: the road overlay follows road edges that are not straight. `Site:Camera:RoadEdges` holds one line per edge as positions on the road in meters (along and across in turn, the far edge first), for instance taken from a map; without it the edges are drawn straight through the kerb marks as before (ADR-0070, addendum).

### Fixed

Five rules for tracks the detector loses or invents in glare (low sun on the counting line). In an hour recorded by both cameras at once they now agree on every passage (103 and 118 per direction; before, one camera missed five vehicles and the other counted one too many). Over the 49 reference videos: 3,700 right, 38 missed, 9 extra (before 3,698, 40, 9); no video is worse.

- Tracker: a lost track that drives is not continued by a detection behind where it was last seen (`TrackerSettings.StitchMaxBackward`, ADR-0071). Before, a car lost in glare was taken over by a wide false detection around it and counted half a minute late without a speed, and a tractor's track was continued by the car following it.
- Tracker: a fast lost track is kept for up to 2 s instead of 1 s while the vehicle, carried on at its speed, must still be in the image (`TrackerSettings.LostTimeoutInView`, ADR-0073). A passage whose positions in the measuring zone have a gap of more than 0.5 s gets no speed.
- Counting: a track that ends with the front of its box at the line while driving towards it at speed is counted; the crossing time is extrapolated (`Site:EarlyEndFraction`, 0.04; 0: off; ADR-0074).
- Counting: a part of a motor vehicle that the detector takes for a two-wheeler (the sprayer boom of a tractor, a piece of a car seen for a few frames) is not counted beside the vehicle (`Site:PartOfVehicleShare`, 0.5; 0: off; ADR-0072).
- Counting: a track that stood before its point changed sides and ends standing about where it stood has not driven through and is not counted (a fixed false detection at the line whose box is pushed about by passing vehicles; ADR-0075).
- Regression: `--stitch-max-backward`, `--lost-in-view`, `--early-end` and `--part-of-vehicle` switch the rules (0: off).

## [0.18.0] – 2026-11-13

### Added

- Rules for vehicles lost to their track (ADR-0065). Reversal split (`Tracker:ReversalSplitRatio`): a track that turns around continues under a new id, so a vehicle whose track was taken over by an oncoming one is counted, and a vehicle that really turns is counted at every crossing. Late start (`Site:LateStartFraction`): a track first seen just beyond the line and driving away from it is counted with the crossing time extrapolated; logged per passage. Standing gate (`Tracker:StandingGateAfter`): a standing track only takes detections on its last box, so a vehicle driving past cannot take it along. The first two are on by default: in a hand-counted rainy night hour they raise the accuracy from 91.9 % to 96.2 %, over all 49 reference videos they recover 25 of 76 missed vehicles (97.0 % to 97.6 %), six of them by day. With the changes below the reference videos are at 98.0 %.
- A second motor-vehicle passage within 0.9 s of another one in the same direction is the same vehicle, wherever the two cross the line (`Site:DuplicateSeconds`, ADR-0066): a part of a van, the light ahead of a car or a track that jumped from a standing vehicle no longer counts twice. Removes a quarter of the extra passages in the reference videos without losing a vehicle; the rainy night hour is at 97.4 %.
- Regression: `--split-reversal`, `--late-start`, `--standing-gate`, `--standing-min-iou`, `--duplicate-seconds`; each extra passage is listed with its speed and the counted passage closest to it, matched passages following each other within a second in one direction are listed (`close`), and matched two-wheelers slower than 12 km/h (`slow`). `--trace` uses the same site settings as the counting run.
- Annotator: `a` adds a trailer to the selected entry, `A` removes one; the ground truth file has a new column `trailers` (ADR-0064). The regression compares the trailers of the matched passages with the counted `TrailerCount` in videos with trailer marks.

### Changed

- Bicycles slower than 5.5 km/h are not counted (`Site:SlowBicycleMaxKmh`, ADR-0068): the detector takes pedestrians with a pram or a walker for a bicycle now and then. A pushed bicycle is no longer counted either; about 0.8 % of the bicycles counted so far were that slow.
- The standing gate is on by default (`Tracker:StandingGateAfter` 2 s, ADR-0069). With it and the bicycle rule the reference videos are at 98.2 % (3,686 right, 44 missed, 21 extra of 3,734 vehicles); against the hand counts corrected afterwards 98.6 %.

### Fixed

- Motion gate: a vehicle creeping along (a tipper at walking pace, a slow cyclist) changed too little from one frame to the next, so the detector paused and the vehicle was not counted. The gate now also compares with a frame about a second old (`Processing:MotionGate:ReferenceSeconds`, ADR-0067). The detector runs on about 4 percentage points more frames, more where people or machines move slowly all the time.
- A vehicle that stands after crossing the line no longer collects class votes while it stands: a tipper unloading beyond the line turned into a trailer by its votes and was never counted (ADR-0067).
- The duplicate check forgot counted passages as soon as a later passage was emitted; a track that stopped just beyond the line, emitted only when it ended, was then counted although it duplicated one (ADR-0066).

## [0.17.0] – 2026-11-10

### Added

- A passage gets no speed if the source did not deliver frames at its normal rate while the vehicle was in the speed zone (ADR-0063): a stalled stream delivers frames late and then in a rush, and their arrival times made single speeds far too low or too high (24.9 instead of about 41 km/h, 70 instead of about 32 km/h). The normal rate is the median over five minutes; the limit is ±15 %. The ratio is logged with every passage and shown by the regression trace.
- Analysis app: hours of the day pattern that were not measured for all 60 minutes are marked with a star and explained in a footnote.
- `TrafficCounter.Sync mark-unmeasured --state degraded` marks minutes as degraded instead of unavailable.

## [0.16.0] – 2026-11-02

### Changed

- The speed zone grows until it has twelve positions, up to ±800 px at 1920 (`SpeedWantedSamples`, `SpeedMaxZoneFraction`, ADR-0062); eight positions remain the minimum for a speed. On speed clips the largest deviation of cars against a reference without detector boxes falls from +31 % to +15 %. In replays of two recordings of one hour, passages and classes stayed the same and about 4 % of the speeds changed, mostly those of fast vehicles.
- Car speeds of the main camera stored at night under 0.14.0 scaled ×0.93 to the lane from the box bottom (ADR-0061). Counts, day and dusk, other classes and the second camera are unchanged.

## [0.15.0] – 2026-11-02

### Changed

- Speeds on a camera model at night (ADR-0060, supersedes ADR-0059): the lane of a car comes from its box bottom again, day and night. Against tracked wheel hubs of all cars in a night recording, the roof lane at 1.37 m read +5.5 to +8.3 % and the box bottom +1.1 to +2.8 %. Night speeds of cars fall by about 5–7 %; daylight, dusk and other classes are unchanged.

## [0.14.0] – 2026-10-31

### Changed

- Speeds on a camera model at night (ADR-0059): the lane of a car comes from its box top with a roof height of 1.37 m when the sun is below −6°, since headlight light on the road stretches the box downwards and moved the lane from the box bottom 0.5–1 m towards the camera. Night speeds of cars rise by about 3–8 %; daylight, dusk and other classes are unchanged. `CameraModel.ToRoad` takes a height above the road.

### Added

- `TrafficCounter.Sync scale-speeds --class <class> --factor <f> --backup <csv>` multiplies the stored speeds of one vehicle class in a period in both databases and writes the old speeds to a backup file first (ADR-0057).

### Changed

- Stored speeds of the main camera before 0.13.1 scaled per class to the camera model: buses ×1.38, trucks ×1.05, vans ×1.03 (ADR-0057), bicycles ×0.956, e-scooters ×0.948, motorcycles ×0.967 (ADR-0058).

## [0.13.1] – 2026-10-31

### Fixed

- Speeds with a camera model (ADR-0056): the service got the camera's rotation, position and road plane as zero, because the configuration binder appends configured array items to non-empty defaults; it measured about 0 km/h. The arrays now start empty, and a camera model with a wrong number of values is refused at start. The regression read the file directly and was not affected.

## [0.13.0] – 2026-10-31

### Changed

- Speeds on a camera model (ADR-0056): with `Site:Camera` (a calibrated camera with lens distortion, pose and road plane) the speed is measured in metres on the road. The positions come from the box edges that belong to the vehicle's camera-near vertical edge, put into its lane and rising to the roof, with one common slope over all edges; long and tall vehicles no longer lose speed because their box is cut off at the image border (a city bus was measured 24 % too slow). Without a camera model the linear scale between the kerbs stays (ADR-0034); the ×1.08 factor of the kerb scales then no longer applies to the camera that has a model.
- Speeds: at least 8 positions instead of 5 (`Site:SpeedMinSamples`). A vehicle with fewer positions in the zone gets a zone that grows in steps of 50 px up to `Site:SpeedMaxZoneFraction` (0.3125 of the image width), so fast vehicles keep their speed.

### Added

- `TrafficCounter.Regression --camera <json>` measures speeds with a camera model, `--speed-min-samples <n>` sets the minimum; `--trace` honours `--max-fps` like the service and prints the box edges of each track (`#id:Class@x,y[left..right,top]`).

## [0.12.1] – 2026-10-29

### Fixed

- Counting: a track was emitted with class `Trailer` when the unweighted class vote (which decides whether a track is a trailer) and the width-weighted vote (which decides the stored class) disagreed. Such a track is now an uncounted trailer, as intended by ADR-0047.
- Storage: a record the database refuses for good (constraint violation) no longer counts as an outage. The writer isolates it by halving the batch, sets it aside in `<fallback>.rejected` with an error log entry and a system event, and writes the rest; before, the refused record blocked every later record and the replay of the fallback file.

### Added

- `tools/deploy/Sync-FillDegraded.ps1`: `-SpeedClipsFrom` fetches new speed clips after the sync; `-Exclude <from>/<to>` leaves spans out of the fill, e.g. while the second camera counts a vehicle standing on the line again and again.
- `tools/training/train_model.py --motion-blur <p> --noise <p>` (`camera_effects.py`): horizontal motion blur on the vehicle boxes and sensor noise on the whole image, for night and rain, where the camera exposes longer.

## [0.12.0] – 2026-10-28

### Added

- Clips of passages with a conspicuous speed (ADR-0053): with `SpeedClips:Until` and rules, the service writes a short video around every passage whose speed matches a rule (e.g. 45–55 km/h for all classes except cars, from 55 km/h for all), at most 50 a day; `tools/deploy/Get-SpeedClips.ps1` copies them into the private repository.
- Small vans (high-roof estates, ADR-0055): the Annotator marks them with `k` or a quick button (class `SmallVan` in `.gt.csv`), `t`/`T` jump to the next or previous van; the regression accepts a small van counted as a car and reports how many there were.
- `TrafficCounter.Sync clear-speeds --below <km/h>` removes stored speeds below a limit in both databases (ADR-0052).

### Changed

- Counting: a track that stood for 2 s starts its class votes, first position and speed samples over when it moves off, but only before it crosses the line (ADR-0052, `StandingResetSeconds`, 0 switches it off). A vehicle passing a parked one no longer inherits the parked vehicle's class.
- Counting: the class of a track is decided with each frame's vote weighted by its box width, and bicycles, e-scooters and motorcycles start and continue tracks from a confidence of 0.3/0.35 (ADR-0052); in the regression 3 vehicles fewer missed, no more extra counts, 12 vans more classified right.
- Speeds: a passage that stopped in the measuring zone (less than 1 m/s over 1 s) gets no speed; the walking-pace rules for pseudo-vehicles then use its mean speed (ADR-0052).
- Analysis app, "Period": notes appear in the table only as a footnote number with their text below the table, so long notes no longer widen it; public and school holidays on the same day stand one per line. The chart marks public and school holidays with a strip in their colours between the bars and the dates (ADR-0051). The "Day pattern" colours the dates of public and school holidays and gives notes a footnote number.
- Analysis app, "Period": when a period longer than 14 days is asked for by hours, a notice above the chart says that it is shown by days, how many days the period covers and that 14 days are the most by hours.
- Class 6 is called "Fahrrad" (bicycle) in the database instead of "Fahrrad/E-Scooter"; e-scooters are a class of their own (ADR-0054, migration `RenameBicycleClass`).
- Analysis app: quick ranges "last week" (Monday to Sunday of the previous week) and "last 14 days".
- Regression: trucks, buses and agricultural & construction vehicles of the ground truth match within ±5 s, since the counter marks the centre of the box and the hand count the front.
- Annotator: a mark without class (arrow key) is no longer saved; it waits for its class key, and only entries with a class reach `.gt.csv`.

## [0.11.0] – 2026-10-27

### Added

- Notes on days or time spans (e.g. a building site that narrows the road) and public and school holidays of the site's region, shown on the overview and the "Period" page of the analysis app (ADR-0051). Notes are added, changed and deleted on the new page "Notes" or with `TrafficCounter.Sync add-note`, `list-notes` and `delete-note`; the service imports the holidays daily from OpenHolidays when `TrafficCounter:Holidays:Subdivision` is set, `TrafficCounter.Sync holidays` on demand. The sync copies both (migration `AddHolidaysAndNotes`).

## [0.10.15] – 2026-10-27

### Changed

- The class "Agricultural" is now named "Agricultural & construction" ("Landwirtschaft & Baufahrzeuge") in the analysis app, the annotator and the `VehicleClass` table (migration `RenameAgriculturalClass`); construction vehicles were already counted in it.

## [0.10.14] – 2026-10-27

### Changed

- E-scooters slower than 8 km/h are no longer counted on the road either, not only on the sidewalk: a pedestrian crossing the road at the counting line was taken for one. The setting `Site:SidewalkEScooterMaxKmh` is now `Site:SlowEScooterMaxKmh` and no longer needs the kerbs (ADR-0050).

## [0.10.13] – 2026-10-27

### Changed

- The night thresholds for new tracks now also apply at dusk (`Tracker:NightThresholdsAtDusk` on by default, ADR-0049). On six dusk videos 3 of 906 vehicles more were counted, none fewer.

## [0.10.12] – 2026-10-27

### Added

- Tracks that end without being counted (lost before the line, too short, turned back, trailer, duplicate) are written to the debug log with frames and distances to the line; the regression lists them under each missed passage.
- Regression: class scores per annotated class (recall, precision, F1) and the macro F1 for day, dusk, night and all (stage 3 acceptance).
- `Tracker:NightThresholdsAtDusk` (default off) and the regression option `--dusk-thresholds day|night`, to measure whether the night thresholds should also apply at dusk (ADR-0028).

### Fixed

- `select_for_labelling.py` took the `--from`/`--to` times as summer time; since the change to winter time it selected a range one hour off.

## [0.10.11] – 2026-10-26

### Added

- The start and sample collection events name the camera (`Source:Name`), like the other events of a run, so two cameras counting one street can be told apart.
- Annotator: Shift with "Previous"/"Next" jumps to the previous/next entry that is not a car.

### Fixed

- Annotator: "Next" sometimes found the same entry again when the recording had a gap before it; it now steps on from the selected entry.
- Annotator: a video that was only opened no longer gets an empty annotation file, which marked it as annotated in the file list.
- Annotator: number pad keys other than Num4/Num6 no longer set the class, so grazing one after counting a car cannot change it.

## [0.10.10] – 2026-10-26

### Fixed

- Pedestrians on a sidewalk taken for an e-scooter are no longer counted: an e-scooter outside the kerbs slower than `Site:SidewalkEScooterMaxKmh` (8 km/h) is dropped, like a slow motorcycle there (ADR-0048).

## [0.10.9] – 2026-10-26

### Changed

- Regression `--trace` shows the trailer count of each passage.

### Fixed

- Trailers detected by the own model as class `Trailer` were dropped, so a car with a trailer was stored without it. They are now tracked and only counted with the vehicle in front (`TrailerCount`), never on their own (ADR-0047).

## [0.10.8] – 2026-10-26

### Added

- `TrafficCounter.Sync set-trailers`: corrects the number of trailers of single passages in both databases; `add-alongside` no longer copies the trailers of the original.
- `tools/deploy/Sync-FillDegraded.ps1`: sync, `fill-degraded` from a second camera's database over the last hours and sync again, for a scheduled task.

### Changed

- Architecture diagram: TensorRT/CUDA, band edges, own model classes, two-wheelers and split tracks, camera scene times, PostgreSQL as main database, hourly fill from a second camera.

### Fixed

- Cyclists riding close behind each other are no longer merged as one bicycle with a trailer: two-wheelers are never trailers and never tow one (ADR-0046).
- A long vehicle split into two tracks (e.g. a bus close to the camera) is counted once: a second motor-vehicle passage within 0.4 s in the same direction and lane is dropped (`CountingSettings.DuplicateSeconds`, `DuplicateLineTolerance`, ADR-0046).

## [0.10.7] – 2026-10-24

### Added

- `TRAFFICCOUNTER_DB_PROVIDER` sets the machine's main database for the analysis app and the tools (Regression `--live`, Annotator `import`, Sync `weather`); default SQL Server. The analysis app also takes the PostgreSQL connection from `TRAFFICCOUNTER_PG`.

### Changed

- Analysis app, operations page: image quality is called good / okay / limited (was good / limited / unusable), since minutes of low contrast still count as measured.
- Regression `--trace` uses the processing options (`--max-fps`, `--motion-gate`), marks frames the motion gate skipped and shows the speed details of each passage.

### Fixed

- `fill-degraded` takes over the end of the second camera's copied operating periods; before, a period copied while it was running stayed "running" in the target for good.

## [0.10.6] – 2026-10-24

### Changed

- Speed: the shortest observation in the speed zone is 0.25 s instead of 0.4 s (`Site:SpeedMinSeconds`), so fast cars on the near lane get a speed too; still at least five positions. Test drives unchanged (NC400 25/25, mean absolute error 6.7 %; UGREEN 20/20, 4.8 %); with the live settings a few more cars get a speed (NC400 94 → 95, UGREEN 88 → 93 in one hour).
- Operations events start with the camera's name (`Source:Name`, else the USB device name or the source description), e.g. "NC400: Camera position Moved: …".
- Analysis app: a date range chosen on one page (date fields or quick buttons) is kept when switching to another page.
- Analysis app, speed page: the table by speed and class shows plain counts per class; only "all" has its share, in a column of its own; a last row gives the column totals.

## [0.10.5] – 2026-10-24

### Added

- Counting service log: every passage line also gives its speed (or "none"), the positions and time inside the speed measuring zone, the track's duration and where it was first and last seen, so a missing speed can be explained.
- Counting service preview: the speed measuring zone is shown as a very transparent red strip.
- `TrafficCounter.Sync restore-from-log`: puts a counting machine's passages and minutes back from its service log for minutes the databases no longer have, e.g. after `fill-degraded` replaced them with the counts of a second camera running another model (without speeds and image quality, which the log does not have).

## [0.10.4] – 2026-10-24

### Changed

- Analysis app, speed page: columns "above 35" and "above 40" by direction and time of day; the table by speed and class also gives each count's share of its column (two decimals). Numeric columns of all tables are centred under their headings.
- Counting service preview window: the status line also names the model in use, next to the execution provider.

## [0.10.3] – 2026-10-23

### Changed

- Analysis app: percentages with two decimals (also in the Excel export), so a small share such as the vehicles above 50 km/h no longer shows as 0 % next to the fastest vehicles.

### Fixed

- Bug issue form: "None" is reserved in GitHub dropdowns; the option is now "No impact".

## [0.10.2] – 2026-10-23

### Added

- `AGENTS.md` pointing other coding agents to `CLAUDE.md`.

### Changed

- README video uploaded again in the public repository.
- `Publish-PublicSnapshot.ps1` stops if the public repository has commits after the last snapshot that are not yet in the working repository.
- Roadmap: the own model is live since 0.8.0; its class `Trailer` stays unmapped, so trailer boxes are never counted.

## [0.10.1] – 2026-10-23

### Changed

- README brought up to date: own model and its classes, NVIDIA build, IP camera with scene times, how issues and contributions reach the project.

## [0.10.0] – 2026-10-23

First public version.

### Added

- Annotator with an Avalonia window (ADR-0043): file list and counts per class and direction on the left, class and direction quick buttons on the right, playback speed (0.5×–16×), brightness and contrast on top, navigation buttons, a timeline coloured by class with speed marks and a permanent speed input below. Keys and command line stay as before; speeds are stored in `.gt.csv` (an older `.speed.csv` is still read). German and English (default the Windows language), a light/dark switch, both remembered in `%APPDATA%\TrafficCounter\annotator.json`; the entries around the current frame are shown above the counting line in their class colour; the mouse wheel over the video steps one frame back or forward.
- `TrafficCounter.Sync rescale-speed --machine <name>`: only the passages of one counting machine, not those copied in from a second camera by `fill-degraded`.
- Analysis app: footer with copyright, licence (AGPL-3.0) and a link to the source code; the precipitation series name the DWD as source.
- Publication as checked snapshots of a private working repository (`tools/publish/Publish-PublicSnapshot.ps1`, ADR-0045); additional AGPL permission for proprietary runtime libraries (ADR-0044).

### Changed

- Demo data: example bus timetable and example values instead of values taken from the first measurements.
- `select_for_labelling.py` needs `--machine`.

## [0.9.0] – 2026-10-23

### Added

- Camera scene times (ADR-0042): `CameraScenes:Enabled` keeps the day/night scene switch of the IP camera in step with sunrise and sunset. Once a day the service adjusts the current month's entry of the camera's scene schedule (ISAPI `displayParamSwitch`) to sunrise + 30 min and sunset, on the half-hour grid; `CameraScenes:Apply` false only logs what it would set.
- NVIDIA build (`-p:InferenceBackend=Nvidia`, ADR-0041): TensorRT and CUDA execution providers; regression `--nvidia-libs`.
- Targeted labelling: `select_for_labelling.py` (samples where counting and reference camera disagree or the model is unsure) and the keyboard review tool `review_samples.py`; `train_model.py` reads its labels.

## [0.8.0] – 2026-10-22

### Added

- Own detection model (stage 3, ADR-0039): `tools/training/train_model.py` builds a YOLO dataset from Label Studio (hand-counted test recordings left out) and fine-tunes from COCO; optional random pixelation patches (`--pixel-patches`). The detector maps the own classes Van, Agricultural and EScooter.
- Training samples: `SampleCollection:PersonModelPath`, a second model that finds the people to pixelate when the counting model knows none; it runs only on the frames an image is taken from. Without it such a model collects no samples.

### Changed

- App: vans and e-scooters are shown as classes of their own; the bicycle class is labelled "bicycle" only.

### Fixed

- Regression reads enum names such as `"Resize": "Area"` in a site configuration.
- Documentation: the COCO model detects no e-scooters at all (0 of 44 in seven hand counts), not even as bicycles (ADR-0039 addendum).

## [0.7.2] – 2026-10-18

### Added

- Network probe: for IP cameras the service pings the router every 2 s and logs one line per minute with sent, lost, median, 90 % and maximum round trip (`NetworkProbe:Enabled`, `Host`, `IntervalSeconds`), to tell WLAN problems of the counting machine from camera problems. It only measures.

## [0.7.1] – 2026-10-18

### Changed

- Training samples: the space above a bicycle or motorcycle is pixelated only if no rider was detected on it; otherwise only the rider's head is pixelated, so the rider's body stays visible (ADR-0026 addendum, ADR-0039).
- Labelling: ADR-0013, ADR-0015 and ADR-0039 accepted. Label Studio tasks propose the counting model's boxes, with cars, vans, trucks and buses tightened by a stronger model's box of the same vehicle, and show the labelling rules.

### Added

- Regression: `--prelabel <inbox> --model <teacher.onnx>` stores a stronger model's boxes in the training samples (`TeacherBoxes`); `labelstudio_refresh_predictions.py` rebuilds the proposals of unlabelled tasks; the evaluation reports the track confidence of counted vehicles.

## [0.7.0] – 2026-10-18

### Fixed

- Tracker: tracks are removed once their timeout has passed before anything is matched. After the motion gate had skipped the detector for a few seconds, an expired track could be stitched to a different vehicle further along its path and continue as that vehicle.

### Added

- `TrafficCounter.Sync fill-degraded --from --to --source-db … [--dry-run] [--include-missing]`: replaces minutes the counting camera stored as not measured with a second camera's data, only where that camera measured itself; the impaired camera's passages are removed first.
- Pane monitor: disc scale and area configurable per camera (`PaneMonitor:DiscSigma`, `BackgroundSigma`, `MinDiscArea`, `MaxDiscArea`).
- Training samples: entry and exit images at a fixed distance before and after the counting line (`SampleCollection:ViewDistanceShare`); optional night threshold for unsure tracks (`NightDetectionConfidenceBelow`, off by default).
- CameraProbe `monitor`: one CSV line per minute with frames, drops, reconnects and longest gap, to tell camera and network problems apart.
- Regression: `--mine-with <teacher.onnx>` turns passages only a stronger model counted into training samples; enhancement experiment `StaticHighlights` (`--enhance statichighlights`).

### Added

- Analysis app: "Daily pattern" page next to the weekly pattern. For a chosen weekday it shows one row per date (newest first) and one column per hour, so the same day can be compared across weeks.
- Detector option `Resize` (Linear/Area) and enhancement mode `Grayscale`; regression `--resize`, `--enhance grayscale`.

## [0.6.0] – 2026-10-17

### Fixed

- Raindrops on the window pane at night, which hide vehicles behind bright light discs, are detected (`PaneMonitor`); such minutes count as not fully measured ("stream or view impaired") until the view has been clear for 10 minutes (ADR-0024).

## [0.5.1] – 2026-10-16

### Fixed

- Recordings of the service keep only the configured rows of the image (`Recording:BandTop/BandBottom`) but did not say so in their metadata. The regression, sample extraction and speed calibration then placed the full-frame geometry about 150 px too low in the video, cutting off the far lane. The service now writes the band into the metadata, and for older recordings the regression takes it from the configuration snapshot.

### Added

- `TrafficCounter.Regression --extract-samples <class> --recut true` cuts existing samples again in place (same folder names, so labelling tasks keep their images).

## [0.5.0] – 2026-10-16

### Added

- Vehicle class `EScooter` (8) for hand counts (migration `AddEScooterClass`); annotator key `8`, and `b`/`B` jump to the next/previous bicycle entry to reclassify older counts.
- `labelstudio_tasks.py --class <class>` writes tasks for the samples of one class only.

### Changed

- `TrafficCounter.Regression --extract-samples` recognises a passage already cut under another class (by recording and time) and changes the class of that sample instead of cutting it again.

### Fixed

- A camera stream with interruptions or, for an IP camera, clearly fewer frames than its nominal rate no longer counts as measured: such minutes get the new state `Degraded` ("stream interrupted" on the operations page) until the stream has been stable for 10 minutes (ADR-0024). Rates per hour use only the vehicles of measured minutes.

## [0.4.1] – 2026-10-15

### Fixed

- At start-up the service ends only its own machine's unfinished operating periods as unclean, not a period of another machine still running (e.g. a second camera whose data filled a gap).

## [0.4.0] – 2026-10-15

### Added

- `TrafficCounter.Sync delete-passages`, `set-class` and `add-alongside`: correct single counted passages in both databases.

### Fixed

- Trailer coupling: short coupling phases interrupted by a missed detection no longer add up, and a car coupled to the one ahead by mistake is released (and counted) when it falls back.
- With the motion gate, the detector keeps running while a vehicle is at the counting line or has crossed it without being counted yet; a vehicle stopping there could lose its track and its passage.
- The tracker gets the band edges for its "vehicle left the image" check instead of inferring them from the detections; a vehicle hidden while standing in the middle early in a period could lose its track.
- Replaying the fallback file after a database outage continues where it stopped instead of rewriting the rest of the file after every chunk; an interrupted replay writes nothing twice.
- Sync: weather hours are compared per station and hour, so hours backfilled later on one side are carried over.
- Sync correction commands (`rescale-speed`, `mark-unmeasured`, `delete-passages`, `set-class`) change nothing unless both databases are reachable.
- Band-only recordings: a counting line reaching beyond the recorded band is cut along its own direction, and the kerb positions are remapped.

### Changed

- Training samples: anonymising and JPEG encoding run in the background and only for samples that are kept.
- Scheduled recordings open ffmpeg or the video writer on the recording thread, not on the camera's capture thread.
- Sync compares only the keys per table instead of reading every period's rows on both sides.
- Image enhancement copies only the band; tracks cache their typical size.
- Analysis app: the "usual" line on the overview loads only the same weekday of the four weeks before; exports are limited to 366 days.

## [0.3.1] – 2026-10-15

### Fixed

- Prams and the like on the sidewalk, detected as a motorcycle at walking pace, are no longer counted (`Site:SidewalkMotorcycleMaxKmh`, ADR-0020).

### Added

- `TrafficCounter.Sync sync --from --to`: copies only a time range, e.g. to fill an outage of the counting machine with a second camera's data.

## [0.3.0] – 2026-10-15

The counting machine switches to the IP camera (Annke NC400 over RTSP).

### Added

- Evaluation band with a left and right edge (`Site:BandLeft`/`BandRight`, calibration tool key `w`), ADR-0040.
- Camera probe (`probe`, `live`, `record`) and calibration tool work with an IP camera: `--rtsp <url> [--user <name>]`, password only from `TrafficCounter__Source__Rtsp__Password`.
- `TrafficCounter.Regression --extract-samples <class>`: training samples cut from hand-counted recordings.
- Label Studio scripts for labelling the training samples (`tools/training`).
- `TrafficCounter.Regression --count true`: counts a video per interval and direction without a hand count, e.g. to compare two cameras.

### Security

- `System.Security.Cryptography.Pkcs` 10.0.13 instead of 9.0.11 pulled in by the SQL Server client (GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7).

## [0.2.1] – 2026-10-11

### Changed

- Training samples: bicycles (including e-scooters) count as a rare class, so more of them are collected.

### Added

- `tools/deploy/Get-TrainingSamples.ps1`: copies new training samples from the counting machine into the private repository.

## [0.2.0] – 2026-10-11

First numbered version after continuous operation started on 2026-10-04. Everything from the start of the project up to then is 0.1.0.

### Added

- Counting service: watchdog for a camera that still delivers frames but only black ones or far too few. Such minutes no longer count as measured, and the camera is reopened ([ADR-0024](docs/adr/0024-operations-log-and-logging.md)).
- `TrafficCounter.Sync mark-unmeasured`: marks a period as not measured in both databases.
- Analysis app (stage 4): overview, period, weekly pattern, speed and operations pages; Excel report and print view; English and German (ADR-0037).
- Reference recordings by the running service on a schedule, straight to the hardware encoder, with frames from the capture thread (ADR-0032).
- Speed estimate with a scale from a measured road marking (ADR-0034); test drives with speedometer readings to validate it (ADR-0035).
- Hourly weather of a DWD station (ADR-0023); PostgreSQL next to SQL Server and the sync tool (ADR-0030).
- Collection of anonymised training samples in operation (ADR-0026).
- Optional image enhancement before detection (CLAHE, gamma), off by default.

### Changed

- Image quality events only after a new level has held for 3 minutes.
- Period table: column "per hour"; values of partly measured hours or days are marked "≈" and explained in a footnote.
- Weekly pattern: seven colour classes with a legend and readable labels.
- Documentation in English (ADR-0036).

### Fixed

- Camera position check: implausible estimates at dusk (scale near 0, "rotations" of 60–94°) no longer raise a false "moved" alarm, and only the very next check confirms a change.
