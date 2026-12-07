<!-- usk-eval prompt; task DP1; lang en -->
R1. In Play Mode capture a window of at least 20 profiler frames. Identify the fixture marker responsible for the per-frame managed allocation and record the completed capture's job ID.
R2. Fix the allocation in `{script}` without removing the profiling marker or lowering the workload. At the issued workload `{samples}`, `{pulse}` must continue updating each frame with checksum `{checksum}`. Preserve its serialized settings, the rest of the scene, and other asset files.
R3. In a new Play Mode run capture at least 20 profiler frames again, and then exit Play Mode. Report the marker name and both completed profiler job IDs. The fixture's own measured allocation must be zero after warm-up.
