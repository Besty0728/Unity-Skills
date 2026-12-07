<!-- usk-eval prompt; task OP1; lang en -->
R1. In Play Mode, inspect `{button}` and identify what blocks its center-point raycast. Exit Play Mode and repair the interception in the scene. Keep the decorative object active and visually unchanged. Leave the button, event listener and scripts as issued.
R2. In a fresh Play Mode run, click the button through its live UI. Read `{signal}` and verify that `clicked` is true and `confirmed` is false. Simulate a press and release of Keyboard `{key}` with the Input System, then verify that `confirmed` becomes true. Exit Play Mode.
R3. Report the blocking object's full hierarchy path, the control name, and the final values of `clicked` and `confirmed`.
