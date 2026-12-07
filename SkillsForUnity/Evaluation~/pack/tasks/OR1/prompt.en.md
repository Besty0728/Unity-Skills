<!-- usk-eval prompt; task OR1; lang en -->
R1. Run the scene in Play Mode with a visible Game View. Use the Frame Debugger capture to find the shader that splits the row into multiple shader groups. Report the shader name and the completed capture job ID.
R2. In Edit Mode change only the mismatched renderer's material to `{shared}`. Leave every material asset, other renderer, object pose and the camera as issued.
R3. In a fresh Play Mode run, capture the frame again and verify the other shader is gone from the draw groups. Exit Play Mode. Report the changed object's full hierarchy path and the second completed capture job ID.
