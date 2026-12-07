<!-- usk-eval prompt; task OV2; lang en -->
R1. Use the camera at `{camera}` to save a 640 by 360 PNG of the board with bounds marks at `{before}`. Find the part in front of the status tile.
R2. Slide only `{move}` along local X until its center lines up with `{marker}` in local X. Keep its other position axes, rotation, scale and components and preserve the rest of the board.
R3. Capture at the same size, with the same camera and marks, at `{after}`. Generate a PNG diff of the two images in `{diff}`. Report all three asset paths and the name of the part occluding the status tile.
