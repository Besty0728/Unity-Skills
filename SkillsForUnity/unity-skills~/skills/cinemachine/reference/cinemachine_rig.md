### cinemachine_rig

Exact request schemas are available through `GET /skills/schema?names=cinemachine_rig&wire=v2`. Each action is sent to `POST /skill/cinemachine_rig` in the JSON body.

#### add_extension

Add a CinemachineExtension to a VCam.
**Parameters:**
- `vcamName` (string): Name of the VCam.
- `instanceId` (int, optional): VCam Instance ID.
- `path` (string, optional): VCam hierarchy path.
- `entityId` (string, optional): VCam entity ID (preferred; the only id on Unity 6000.4+).
- `extensionName` (string): Type name of the extension (e.g., "CinemachineStoryboard", "CinemachineImpulseListener").

#### configure_manager

Configure ClearShot/StateDriven/Sequencer camera manager properties in one call. A parameter for a manager type the target lacks, an unresolved `animatorName` (or one without an Animator) and an unknown blend style are rejected before anything is written.
**Parameters:**
- `cameraName` (string, optional): Camera manager name. Provide one of name/entityId/instanceId/path.
- `cameraInstanceId` (int, optional): Camera manager Instance ID.
- `cameraPath` (string, optional): Camera manager hierarchy path.
- `cameraEntityId` (string, optional): Camera manager entity ID (preferred; the only id on Unity 6000.4+).
- `activateAfter` (float, optional): ClearShot — delay before activation.
- `minDuration` (float, optional): ClearShot — minimum duration on a shot.
- `randomizeChoice` (bool, optional): ClearShot — randomize shot selection.
- `animatorName` (string, optional): StateDriven — name of the GameObject carrying the Animator.
- `layerIndex` (int, optional): StateDriven — Animator layer index.
- `defaultBlendStyle` (string, optional): Default blend style (shared by ClearShot/StateDriven).
- `defaultBlendTime` (float, optional): Default blend duration in seconds.
- `loop` (bool, optional): Sequencer — loop playback.

#### configure_extension

Configure a Cinemachine extension (`CinemachineConfiner`, `CinemachineDeoccluder`/`Collider`, `CinemachineFollowZoom`, `CinemachineGroupFraming`, etc.). If `extensionName` is omitted, the first extension on the VCam is used; an `extensionName` the VCam does not carry and an unresolved `boundingShapeName` are rejected. Settings that could not be written are listed in `warnings`.
**Parameters:**
- `vcamName` (string, optional): VCam name. Provide one of name/entityId/instanceId/path.
- `instanceId` (int, optional): VCam Instance ID.
- `path` (string, optional): VCam hierarchy path.
- `entityId` (string, optional): VCam entity ID (preferred; the only id on Unity 6000.4+).
- `extensionName` (string, optional): Extension type name (e.g. `CinemachineConfiner`).

Confiner:
- `boundingShapeName` (string, optional): Name of the bounding shape GameObject.
- `damping` (float, optional): Damping applied when confining.
- `slowingDistance` (float, optional): Slow-down distance inside the bounding shape.

Deoccluder / Collider:
- `cameraRadius` (float, optional): Camera collision radius.
- `strategy` (string, optional): Deocclusion strategy name.
- `maximumEffort` (int, optional): Maximum raycast iterations.
- `smoothingTime` (float, optional): Smoothing time for occlusion changes.

FollowZoom:
- `width` (float, optional): Target width in world units.
- `fovMin` / `fovMax` (float, optional): FOV clamp range.

GroupFraming:
- `framingMode` (string, optional): Framing mode name.
- `framingSize` (float, optional): Desired framing size.
- `sizeAdjustment` (string, optional): Size adjustment strategy name.

#### configure_impulse

Configure `CinemachineImpulseSource` definition (shape, duration, gains). If no source is specified, the first `CinemachineImpulseSource` in the scene is used.
**Parameters:**
- `sourceName` (string, optional): Source name. Provide one of name/entityId/instanceId/path; omit all to pick the first source.
- `sourceInstanceId` (int, optional): Source Instance ID.
- `sourcePath` (string, optional): Source hierarchy path.
- `sourceEntityId` (string, optional): Source entity ID (preferred; the only id on Unity 6000.4+).
- `amplitudeGain` (float, optional): Amplitude gain multiplier.
- `frequencyGain` (float, optional): Frequency gain multiplier.
- `impactRadius` (float, optional): Impact radius in world units.
- `duration` (float, optional): Signal duration in seconds.
- `dissipationRate` (float, optional): Dissipation rate over distance.

#### clearshot

Create a Cinemachine Clear Shot Camera.
**Parameters:**
- `name` (string): Name of the new GameObject.

#### freelook

Create a FreeLook camera. CM2 uses `CinemachineFreeLook`; CM3 builds `CinemachineCamera` + `OrbitalFollow(ThreeRing)` + `RotationComposer`.
**Parameters:**
- `name` (string): Name of the new GameObject.
- `followName` (string, optional): GameObject to follow.
- `lookAtName` (string, optional): GameObject to look at.

#### mixing

Create a Cinemachine Mixing Camera.
**Parameters:**
- `name` (string): Name of the new GameObject.

#### sequencer

Create a Sequencer camera (CM3) or BlendList camera (CM2) that plays child cameras in sequence.
**Parameters:**
- `name` (string): Name of the new GameObject.
- `loop` (bool): Whether to loop the sequence (default `false`).

#### state_driven

Create a Cinemachine State Driven Camera.
**Parameters:**
- `name` (string): Name of the new GameObject.
- `targetAnimatorName` (string, optional): Name of the GameObject with the Animator to bind.

#### target_group

Create a CinemachineTargetGroup.
**Parameters:**
- `name` (string): Name of the new TargetGroup GameObject.

#### brain

Get info about the Active Camera and Blend.
**Parameters:**
- None.

#### impulse_generate

Trigger an Impulse at location or via Source.
**Parameters:**
- `sourceParams` (string, optional): JSON string for parameters, e.g., `{"velocity": {"x": 0, "y": -1, "z": 0}}`.

#### mixing_weight

Set the weight of a child camera within a Mixing Camera.
**Parameters:**
- `mixerName` (string, optional): Name of the Mixing Camera.
- `mixerInstanceId` (int, optional): Mixing Camera instance ID.
- `mixerPath` (string, optional): Mixing Camera hierarchy path.
- `mixerEntityId` (string, optional): Mixing Camera entity ID (preferred; the only id on Unity 6000.4+).
- `childName` (string, optional): Name of the child VCam.
- `childInstanceId` (int, optional): Child VCam instance ID.
- `childPath` (string, optional): Child VCam hierarchy path.
- `childEntityId` (string, optional): Child VCam entity ID (preferred; the only id on Unity 6000.4+).
- `weight` (float): Weight value, usually 0.0–1.0 (default 1).

#### remove_extension

Remove a CinemachineExtension from a VCam.
**Parameters:**
- `vcamName` (string): Name of the VCam.
- `instanceId` (int, optional): VCam Instance ID.
- `path` (string, optional): VCam hierarchy path.
- `entityId` (string, optional): VCam entity ID (preferred; the only id on Unity 6000.4+).
- `extensionName` (string): Type name of the extension.

#### sequencer_instruction

Add a child camera instruction to a Sequencer/BlendList camera.
**Parameters:**
- `sequencerName` (string, optional): Sequencer camera name.
- `sequencerInstanceId` (int, optional): Sequencer Instance ID.
- `sequencerPath` (string, optional): Sequencer hierarchy path.
- `sequencerEntityId` (string, optional): Sequencer entity ID (preferred; the only id on Unity 6000.4+).
- `childCameraName` (string, optional): Child VCam name.
- `childInstanceId` (int, optional): Child VCam Instance ID.
- `childPath` (string, optional): Child VCam hierarchy path.
- `childEntityId` (string, optional): Child VCam entity ID (preferred; the only id on Unity 6000.4+).
- `hold` (float): Duration to hold on this child in seconds (default `2`).
- `blendStyle` (string): Blend style to use entering this child (default `EaseInOut`).
- `blendTime` (float): Blend duration in seconds (default `2`).

Provide at least one identifier for each of sequencer and child camera.

#### blend

Set default blend or per-camera-pair blend on the CinemachineBrain. Leave `fromCamera`/`toCamera` empty for default blend.
**Parameters:**
- `style` (string): Blend style — `Cut`/`EaseInOut`/`EaseIn`/`EaseOut`/`HardIn`/`HardOut`/`Linear` (default `EaseInOut`).
- `time` (float): Blend duration in seconds (default `2`).
- `fromCamera` (string, optional): Source VCam name for per-pair blend.
- `toCamera` (string, optional): Destination VCam name for per-pair blend.

#### configure_brain

Configure CinemachineBrain properties: update method, default blend, debug display.
**Parameters:**
- `updateMethod` (string, optional): `FixedUpdate`/`LateUpdate`/`SmartUpdate`/`ManualUpdate`.
- `blendUpdateMethod` (string, optional): `FixedUpdate`/`LateUpdate`.
- `defaultBlendStyle` (string, optional): Blend style name (see `cinemachine_rig:blend`).
- `defaultBlendTime` (float, optional): Default blend duration in seconds.
- `showDebugText` (bool, optional): Show Cinemachine debug text overlay.
- `showCameraFrustum` (bool, optional): Draw active camera frustum gizmo.
- `ignoreTimeScale` (bool, optional): Ignore `Time.timeScale` for blends.

#### spline

Assign a SplineContainer to a VCam's SplineDolly component (Body stage).
**Parameters:**
- `vcamName` (string): Name of the VCam.
- `vcamInstanceId` (int, optional): VCam instance ID.
- `vcamPath` (string, optional): VCam hierarchy path.
- `vcamEntityId` (string, optional): VCam entity ID (preferred; the only id on Unity 6000.4+).
- `splineName` (string): Name of the GameObject with SplineContainer.
- `splineInstanceId` (int, optional): SplineContainer GameObject instance ID.
- `splinePath` (string, optional): SplineContainer GameObject hierarchy path.
- `splineEntityId` (string, optional): SplineContainer GameObject entity ID (preferred; the only id on Unity 6000.4+).

#### state_instruction

Add a state mapping instruction to a State Driven Camera.
**Parameters:**
- `cameraName` (string, optional): Name of the State Driven Camera.
- `cameraInstanceId` (int, optional): State Driven Camera instance ID.
- `cameraPath` (string, optional): State Driven Camera hierarchy path.
- `cameraEntityId` (string, optional): State Driven Camera entity ID (preferred; the only id on Unity 6000.4+).
- `stateName` (string): Name of the animation state (e.g., "Run").
- `childCameraName` (string, optional): Name of the child VCam to activate for this state.
- `childInstanceId` (int, optional): Child VCam instance ID.
- `childPath` (string, optional): Child VCam hierarchy path.
- `childEntityId` (string, optional): Child VCam entity ID (preferred; the only id on Unity 6000.4+).
- `minDuration` (float, optional): Minimum duration in seconds (default 0).
- `activateAfter` (float, optional): Delay in seconds before activation (default 0).

#### target_group_add

Add or update a member in a TargetGroup.
**Parameters:**
- `groupName` (string): Name of the TargetGroup.
- `groupInstanceId` (int, optional): TargetGroup instance ID.
- `groupPath` (string, optional): TargetGroup hierarchy path.
- `groupEntityId` (string, optional): TargetGroup entity ID (preferred; the only id on Unity 6000.4+).
- `targetName` (string): Name of the member GameObject.
- `targetInstanceId` (int, optional): Member GameObject instance ID.
- `targetPath` (string, optional): Member GameObject hierarchy path.
- `targetEntityId` (string, optional): Member GameObject entity ID (preferred; the only id on Unity 6000.4+).
- `weight` (float): Member weight (default 1).
- `radius` (float): Member radius (default 1).

#### target_group_remove

Remove a member from a TargetGroup.
**Parameters:**
- `groupName` (string): Name of the TargetGroup.
- `groupInstanceId` (int, optional): TargetGroup instance ID.
- `groupPath` (string, optional): TargetGroup hierarchy path.
- `groupEntityId` (string, optional): TargetGroup entity ID (preferred; the only id on Unity 6000.4+).
- `targetName` (string): Name of the member GameObject.
- `targetInstanceId` (int, optional): Member GameObject instance ID.
- `targetPath` (string, optional): Member GameObject hierarchy path.
- `targetEntityId` (string, optional): Member GameObject entity ID (preferred; the only id on Unity 6000.4+).
