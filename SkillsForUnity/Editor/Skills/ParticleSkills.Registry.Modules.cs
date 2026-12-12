#if COM_UNITY_MODULES_PARTICLESYSTEM
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;


namespace UnitySkills
{
    public static partial class ParticleSkills
    {
        internal sealed partial class ParticleRegistry
        {
            // ===================== velocityOverLifetime =====================

            private static ModuleAdapter BuildVelocityOverLifetime()
            {
                var b = ParticleModule("velocityOverLifetime", "VelocityOverLifetimeModule", "Velocity over Lifetime: linear velocity curves, space, orbital velocity (with its centre offset), radial velocity and speed modifier.")
                    .Bool("enabled", p => p.System.velocityOverLifetime.enabled, (p, v) => { var m = p.System.velocityOverLifetime; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Curve("x", p => p.System.velocityOverLifetime.x, (p, v) => { var m = p.System.velocityOverLifetime; m.x = v; },
                        "units/second", Lifetime, "Velocity along X (x, y and z must share one mode).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("y", p => p.System.velocityOverLifetime.y, (p, v) => { var m = p.System.velocityOverLifetime; m.y = v; },
                        "units/second", Lifetime, "Velocity along Y.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("z", p => p.System.velocityOverLifetime.z, (p, v) => { var m = p.System.velocityOverLifetime; m.z = v; },
                        "units/second", Lifetime, "Velocity along Z.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Enum("space", p => p.System.velocityOverLifetime.space, (p, v) => { var m = p.System.velocityOverLifetime; m.space = v; },
                        "Space of x/y/z.", ParticleSystemSimulationSpace.Local, ParticleSystemSimulationSpace.World)
                    .Curve("orbitalX", p => p.System.velocityOverLifetime.orbitalX, (p, v) => { var m = p.System.velocityOverLifetime; m.orbitalX = v; },
                        "radians/second", Lifetime, "Angular velocity around the system centre about the X axis (orbitalX, orbitalY and orbitalZ must share one mode).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("orbitalY", p => p.System.velocityOverLifetime.orbitalY, (p, v) => { var m = p.System.velocityOverLifetime; m.orbitalY = v; },
                        "radians/second", Lifetime, "Angular velocity around the system centre about the Y axis.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("orbitalZ", p => p.System.velocityOverLifetime.orbitalZ, (p, v) => { var m = p.System.velocityOverLifetime; m.orbitalZ = v; },
                        "radians/second", Lifetime, "Angular velocity around the system centre about the Z axis.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("orbitalOffsetX", p => p.System.velocityOverLifetime.orbitalOffsetX, (p, v) => { var m = p.System.velocityOverLifetime; m.orbitalOffsetX = v; },
                        "units", Lifetime, "Offset of the orbit centre along X (orbitalOffsetX, orbitalOffsetY and orbitalOffsetZ must share one mode).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("orbitalOffsetY", p => p.System.velocityOverLifetime.orbitalOffsetY, (p, v) => { var m = p.System.velocityOverLifetime; m.orbitalOffsetY = v; },
                        "units", Lifetime, "Offset of the orbit centre along Y.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("orbitalOffsetZ", p => p.System.velocityOverLifetime.orbitalOffsetZ, (p, v) => { var m = p.System.velocityOverLifetime; m.orbitalOffsetZ = v; },
                        "units", Lifetime, "Offset of the orbit centre along Z.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("radial", p => p.System.velocityOverLifetime.radial, (p, v) => { var m = p.System.velocityOverLifetime; m.radial = v; },
                        "units/second", Lifetime, "Velocity away from the system centre.")
                    .Curve("speedModifier", p => p.System.velocityOverLifetime.speedModifier, (p, v) => { var m = p.System.velocityOverLifetime; m.speedModifier = v; },
                        "multiplier", Lifetime, "Speed multiplier that keeps the direction.")
                    .SameMode(null, "x", "y", "z")
                    .SameMode(null, "orbitalX", "orbitalY", "orbitalZ")
                    .SameMode(null, "orbitalOffsetX", "orbitalOffsetY", "orbitalOffsetZ")
                    .Rule(check =>
                    {
                        var offsets = new[] { "orbitalOffsetX", "orbitalOffsetY", "orbitalOffsetZ" }.Where(check.Has).ToList();
                        bool noOrbit = new[] { "orbitalX", "orbitalY", "orbitalZ" }.All(name =>
                            check.Effective(name) is ParticleSystem.MinMaxCurve orbital && orbital.mode == ParticleSystemCurveMode.Constant && orbital.constant == 0f);
                        if (offsets.Count > 0 && noOrbit)
                            check.Warn($"{check.PathOf(offsets[0])}: the orbit centre offset has no effect while orbitalX, orbitalY and orbitalZ are all 0.");
                    });
                return b.Module;
            }

            // ===================== limitVelocityOverLifetime =====================

            private static ModuleAdapter BuildLimitVelocityOverLifetime()
            {
                var b = P1Module("limitVelocityOverLifetime", "LimitVelocityOverLifetimeModule", "Limit Velocity over Lifetime: a speed limit (one for all axes or one per axis), dampen and drag.")
                    .Bool("enabled", p => p.System.limitVelocityOverLifetime.enabled, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Bool("separateAxes", p => p.System.limitVelocityOverLifetime.separateAxes, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.separateAxes = v; },
                        "Limit each axis on its own (limitX/Y/Z and space) instead of the overall speed (limit).")
                    .Default(false)
                    .Curve("limit", p => p.System.limitVelocityOverLifetime.limit, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.limit = v; },
                        "units/second", Lifetime, "Speed limit while separateAxes is false (stored apart from limitX).", min: 0)
                    .Curve("limitX", p => p.System.limitVelocityOverLifetime.limitX, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.limitX = v; },
                        "units/second", Lifetime, "Speed limit along X (separateAxes only; limitX, limitY and limitZ must share one mode).", min: 0)
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Curve("limitY", p => p.System.limitVelocityOverLifetime.limitY, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.limitY = v; },
                        "units/second", Lifetime, "Speed limit along Y (separateAxes only).", min: 0)
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Curve("limitZ", p => p.System.limitVelocityOverLifetime.limitZ, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.limitZ = v; },
                        "units/second", Lifetime, "Speed limit along Z (separateAxes only).", min: 0)
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Enum("space", p => p.System.limitVelocityOverLifetime.space, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.space = v; },
                        "Space of limitX/Y/Z (separateAxes only).", ParticleSystemSimulationSpace.Local, ParticleSystemSimulationSpace.World)
                    .Float("dampen", p => p.System.limitVelocityOverLifetime.dampen, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.dampen = v; },
                        "ratio", 0, 1, "How much of the velocity above the limit is removed on each step (0.5 dampens the excess by 50%, 1 clamps hard); 0, the default of a new system, disables the speed limit.")
                    .Default(0f)
                    .Curve("drag", p => p.System.limitVelocityOverLifetime.drag, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.drag = v; },
                        "drag coefficient", Lifetime, "Drag applied to each particle over its lifetime; multiplyDragByParticleSize and multiplyDragByParticleVelocity (both on in a new system) also scale it by the particle's size and speed.", min: 0)
                    .Bool("multiplyDragByParticleSize", p => p.System.limitVelocityOverLifetime.multiplyDragByParticleSize, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.multiplyDragByParticleSize = v; },
                        "Scale the drag by the particle size.")
                    .Bool("multiplyDragByParticleVelocity", p => p.System.limitVelocityOverLifetime.multiplyDragByParticleVelocity, (p, v) => { var m = p.System.limitVelocityOverLifetime; m.multiplyDragByParticleVelocity = v; },
                        "Scale the drag by the particle speed.")
                    .Axis("separateAxes", new[] { "limit" }, new[] { "limitX", "limitY", "limitZ" })
                    .SameMode("separateAxes", "limitX", "limitY", "limitZ")
                    .Rule(check =>
                    {
                        if (check.Has("space") && check.Effective("separateAxes") is bool separate && !separate)
                            check.Warn($"{check.PathOf("space")}: space only applies while separateAxes is true.");
                        var limits = new[] { "limit", "limitX", "limitY", "limitZ" }.Where(check.Has).ToList();
                        if (limits.Count > 0 && check.Effective("dampen") is float dampen && dampen <= 0f)
                            check.Warn($"{check.PathOf(limits[0])}: dampen is 0, so the speed limit removes nothing; raise dampen (1 clamps hard). Drag works regardless.");
                    });
                return b.Module;
            }

            // ===================== inheritVelocity =====================

            private static ModuleAdapter BuildInheritVelocity()
            {
                var b = P1Module("inheritVelocity", "InheritVelocityModule", "Inherit Velocity: the part of the emitter's velocity that particles inherit (see main.emitterVelocityMode for where that velocity comes from).")
                    .Bool("enabled", p => p.System.inheritVelocity.enabled, (p, v) => { var m = p.System.inheritVelocity; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Enum<ParticleSystemInheritVelocityMode>("mode", p => p.System.inheritVelocity.mode, (p, v) => { var m = p.System.inheritVelocity; m.mode = v; },
                        "Initial applies the emitter velocity once when a particle is born; Current applies it on every frame.")
                    .Curve("curve", p => p.System.inheritVelocity.curve, (p, v) => { var m = p.System.inheritVelocity; m.curve = v; },
                        "multiplier of the emitter velocity", Lifetime, "Proportion of the emitter velocity a particle inherits (may be negative).")
                    .Rule(check =>
                    {
                        if (!check.Has("mode") && !check.Has("curve"))
                            return;
                        if (check.Effective(ParticleSkills.Registry.Module("main"), "simulationSpace") is ParticleSystemSimulationSpace space && space == ParticleSystemSimulationSpace.Local)
                            check.Warn($"{check.PathOf(check.Has("curve") ? "curve" : "mode")}: Inherit Velocity has no effect while main.simulationSpace is Local; use World.");
                    });
                return b.Module;
            }

            // ===================== lifetimeByEmitterSpeed =====================

            private static ModuleAdapter BuildLifetimeByEmitterSpeed()
            {
                var b = P1Module("lifetimeByEmitterSpeed", "LifetimeByEmitterSpeedModule", "Lifetime by Emitter Speed: scales the start lifetime of a particle by the emitter's speed when it is born.")
                    .Bool("enabled", p => p.System.lifetimeByEmitterSpeed.enabled, (p, v) => { var m = p.System.lifetimeByEmitterSpeed; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Curve("curve", p => p.System.lifetimeByEmitterSpeed.curve, (p, v) => { var m = p.System.lifetimeByEmitterSpeed; m.curve = v; },
                        "multiplier of the start lifetime", SpeedRange, "Factor applied to the start lifetime; a Curve or TwoCurves reads the emitter speed mapped over range.", min: 0)
                    .Default(new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f, 0f, -0.8f), new Keyframe(1f, 0.2f, -0.8f, 0f))))
                    .Vector2("range", p => p.System.lifetimeByEmitterSpeed.range, (p, v) => { var m = p.System.lifetimeByEmitterSpeed; m.range = v; },
                        "units/second", 0, null, "Emitter speed range mapped onto the curve (x -> 0, y -> 1; x <= y); ignored by a constant multiplier.")
                    .Rule(check =>
                    {
                        CheckSpeedRange(check);
                        if (check.Has("range") && IsConstantCurve(check.Effective("curve")))
                            check.Warn($"{check.PathOf("range")}: range only maps the emitter speed onto a Curve or TwoCurves multiplier; a constant multiplier ignores it.");
                    });
                return b.Module;
            }

            // ===================== forceOverLifetime =====================

            private static ModuleAdapter BuildForceOverLifetime()
            {
                var b = P1Module("forceOverLifetime", "ForceOverLifetimeModule", "Force over Lifetime: a force applied to each particle, per axis, in local or world space.")
                    .Bool("enabled", p => p.System.forceOverLifetime.enabled, (p, v) => { var m = p.System.forceOverLifetime; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Curve("x", p => p.System.forceOverLifetime.x, (p, v) => { var m = p.System.forceOverLifetime; m.x = v; },
                        "units/second squared", Lifetime, "Force along X (x, y and z must share one mode).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("y", p => p.System.forceOverLifetime.y, (p, v) => { var m = p.System.forceOverLifetime; m.y = v; },
                        "units/second squared", Lifetime, "Force along Y.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("z", p => p.System.forceOverLifetime.z, (p, v) => { var m = p.System.forceOverLifetime; m.z = v; },
                        "units/second squared", Lifetime, "Force along Z.")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Enum("space", p => p.System.forceOverLifetime.space, (p, v) => { var m = p.System.forceOverLifetime; m.space = v; },
                        "Space of x/y/z.", ParticleSystemSimulationSpace.Local, ParticleSystemSimulationSpace.World)
                    .Bool("randomized", p => p.System.forceOverLifetime.randomized, (p, v) => { var m = p.System.forceOverLifetime; m.randomized = v; },
                        "Pick a new random force between the two values on every frame (TwoConstants or TwoCurves only).")
                    .Default(false)
                    .SameMode(null, "x", "y", "z")
                    .Rule(check =>
                    {
                        if ((check.Has("randomized") || check.Has("x") || check.Has("y") || check.Has("z")) &&
                            check.Effective("randomized") is bool randomized && randomized &&
                            check.Effective("x") is ParticleSystem.MinMaxCurve force &&
                            (force.mode == ParticleSystemCurveMode.Constant || force.mode == ParticleSystemCurveMode.Curve))
                            check.Warn($"{check.PathOf("randomized")}: randomized only has an effect with TwoConstants or TwoCurves force (it is {force.mode}).");
                    });
                return b.Module;
            }

            // ===================== colorOverLifetime =====================

            private static ModuleAdapter BuildColorOverLifetime()
            {
                var b = ParticleModule("colorOverLifetime", "ColorOverLifetimeModule", "Color over Lifetime: a gradient multiplied with the start colour.")
                    .Bool("enabled", p => p.System.colorOverLifetime.enabled, (p, v) => { var m = p.System.colorOverLifetime; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Gradient("color", p => p.System.colorOverLifetime.color, (p, v) => { var m = p.System.colorOverLifetime; m.color = v; },
                        Lifetime, "Colour and alpha over the particle lifetime (Gradient or TwoGradients, as in the Inspector).",
                        ParticleSystemGradientMode.Gradient, ParticleSystemGradientMode.TwoGradients);
                return b.Module;
            }

            // ===================== colorBySpeed =====================

            private static ModuleAdapter BuildColorBySpeed()
            {
                var b = P1Module("colorBySpeed", "ColorBySpeedModule", "Color by Speed: a gradient multiplied with the particle colour, read at the particle's speed mapped over range.")
                    .Bool("enabled", p => p.System.colorBySpeed.enabled, (p, v) => { var m = p.System.colorBySpeed; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Gradient("color", p => p.System.colorBySpeed.color, (p, v) => { var m = p.System.colorBySpeed; m.color = v; },
                        SpeedRange, "Colour and alpha over the speed range (Gradient or TwoGradients, as in the Inspector).",
                        ParticleSystemGradientMode.Gradient, ParticleSystemGradientMode.TwoGradients)
                    .Vector2("range", p => p.System.colorBySpeed.range, (p, v) => { var m = p.System.colorBySpeed; m.range = v; },
                        "units/second", 0, null, "Speed range mapped onto the gradient (x -> 0, y -> 1; x <= y).")
                    .Rule(CheckSpeedRange);
                return b.Module;
            }

            // ===================== sizeOverLifetime =====================

            private static ModuleAdapter BuildSizeOverLifetime()
            {
                var curves = new[] { ParticleSystemCurveMode.Curve, ParticleSystemCurveMode.TwoCurves };
                var b = ParticleModule("sizeOverLifetime", "SizeOverLifetimeModule", "Size over Lifetime: size multiplier curves.")
                    .Bool("enabled", p => p.System.sizeOverLifetime.enabled, (p, v) => { var m = p.System.sizeOverLifetime; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Bool("separateAxes", p => p.System.sizeOverLifetime.separateAxes, (p, v) => { var m = p.System.sizeOverLifetime; m.separateAxes = v; },
                        "Use x/y/z instead of size.")
                    .Default(false)
                    .Curve("size", p => p.System.sizeOverLifetime.size, (p, v) => { var m = p.System.sizeOverLifetime; m.size = v; },
                        "multiplier of the start size", Lifetime, "Size multiplier (while separateAxes is false; stored as x).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Curve("x", p => p.System.sizeOverLifetime.x, (p, v) => { var m = p.System.sizeOverLifetime; m.x = v; },
                        "multiplier of the start size", Lifetime, "Size multiplier along X (separateAxes only).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Curve("y", p => p.System.sizeOverLifetime.y, (p, v) => { var m = p.System.sizeOverLifetime; m.y = v; },
                        "multiplier of the start size", Lifetime, "Size multiplier along Y (separateAxes only).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Curve("z", p => p.System.sizeOverLifetime.z, (p, v) => { var m = p.System.sizeOverLifetime; m.z = v; },
                        "multiplier of the start size", Lifetime, "Size multiplier along Z (separateAxes only).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Axis("separateAxes", new[] { "size" }, new[] { "x", "y", "z" })
                    .SameMode("separateAxes", "x", "y", "z");
                return b.Module;
            }

            // ===================== sizeBySpeed =====================

            private static ModuleAdapter BuildSizeBySpeed()
            {
                var curves = new[] { ParticleSystemCurveMode.Curve, ParticleSystemCurveMode.TwoCurves };
                var b = P1Module("sizeBySpeed", "SizeBySpeedModule", "Size by Speed: a size multiplier curve read at the particle's speed mapped over range.")
                    .Bool("enabled", p => p.System.sizeBySpeed.enabled, (p, v) => { var m = p.System.sizeBySpeed; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Bool("separateAxes", p => p.System.sizeBySpeed.separateAxes, (p, v) => { var m = p.System.sizeBySpeed; m.separateAxes = v; },
                        "Use x/y/z instead of size.")
                    .Default(false)
                    .Curve("size", p => p.System.sizeBySpeed.size, (p, v) => { var m = p.System.sizeBySpeed; m.size = v; },
                        "multiplier of the start size", SpeedRange, "Size multiplier (while separateAxes is false; stored as x).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Curve("x", p => p.System.sizeBySpeed.x, (p, v) => { var m = p.System.sizeBySpeed; m.x = v; },
                        "multiplier of the start size", SpeedRange, "Size multiplier along X (separateAxes only).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Curve("y", p => p.System.sizeBySpeed.y, (p, v) => { var m = p.System.sizeBySpeed; m.y = v; },
                        "multiplier of the start size", SpeedRange, "Size multiplier along Y (separateAxes only).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Curve("z", p => p.System.sizeBySpeed.z, (p, v) => { var m = p.System.sizeBySpeed; m.z = v; },
                        "multiplier of the start size", SpeedRange, "Size multiplier along Z (separateAxes only).", modes: curves)
                    .Default(LinearCurve(0f, 1f))
                    .Vector2("range", p => p.System.sizeBySpeed.range, (p, v) => { var m = p.System.sizeBySpeed; m.range = v; },
                        "units/second", 0, null, "Speed range mapped onto the curves (x -> 0, y -> 1; x <= y).")
                    .Axis("separateAxes", new[] { "size" }, new[] { "x", "y", "z" })
                    .SameMode("separateAxes", "x", "y", "z")
                    .Rule(CheckSpeedRange);
                return b.Module;
            }

            // ===================== rotationOverLifetime =====================

            private static ModuleAdapter BuildRotationOverLifetime()
            {
                var b = P1Module("rotationOverLifetime", "RotationOverLifetimeModule", "Rotation over Lifetime: angular velocity of each particle in RADIANS per second (the Inspector shows degrees).")
                    .Bool("enabled", p => p.System.rotationOverLifetime.enabled, (p, v) => { var m = p.System.rotationOverLifetime; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Bool("separateAxes", p => p.System.rotationOverLifetime.separateAxes, (p, v) => { var m = p.System.rotationOverLifetime; m.separateAxes = v; },
                        "Rotate around X and Y as well; while false only z (the Inspector's \"Angular Velocity\") applies.")
                    .Default(false)
                    .Curve("x", p => p.System.rotationOverLifetime.x, (p, v) => { var m = p.System.rotationOverLifetime; m.x = v; },
                        "radians/second", Lifetime, "Angular velocity around X (separateAxes only; x, y and z must share one mode).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("y", p => p.System.rotationOverLifetime.y, (p, v) => { var m = p.System.rotationOverLifetime; m.y = v; },
                        "radians/second", Lifetime, "Angular velocity around Y (separateAxes only).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("z", p => p.System.rotationOverLifetime.z, (p, v) => { var m = p.System.rotationOverLifetime; m.z = v; },
                        "radians/second", Lifetime, "Angular velocity around Z; the only axis while separateAxes is false (the Inspector's \"Angular Velocity\").")
                    .Default(new ParticleSystem.MinMaxCurve(Mathf.PI / 4f))
                    .Axis("separateAxes", new string[0], new[] { "x", "y" })
                    .SameMode("separateAxes", "x", "y", "z");
                return b.Module;
            }

            // ===================== rotationBySpeed =====================

            private static ModuleAdapter BuildRotationBySpeed()
            {
                var b = P1Module("rotationBySpeed", "RotationBySpeedModule", "Rotation by Speed: angular velocity in RADIANS per second (the Inspector shows degrees), read at the particle's speed mapped over range.")
                    .Bool("enabled", p => p.System.rotationBySpeed.enabled, (p, v) => { var m = p.System.rotationBySpeed; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Bool("separateAxes", p => p.System.rotationBySpeed.separateAxes, (p, v) => { var m = p.System.rotationBySpeed; m.separateAxes = v; },
                        "Rotate around X and Y as well; while false only z (the Inspector's \"Angular Velocity\") applies.")
                    .Default(false)
                    .Curve("x", p => p.System.rotationBySpeed.x, (p, v) => { var m = p.System.rotationBySpeed; m.x = v; },
                        "radians/second", SpeedRange, "Angular velocity around X (separateAxes only; x, y and z must share one mode).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("y", p => p.System.rotationBySpeed.y, (p, v) => { var m = p.System.rotationBySpeed; m.y = v; },
                        "radians/second", SpeedRange, "Angular velocity around Y (separateAxes only).")
                    .Default(new ParticleSystem.MinMaxCurve(0f))
                    .Curve("z", p => p.System.rotationBySpeed.z, (p, v) => { var m = p.System.rotationBySpeed; m.z = v; },
                        "radians/second", SpeedRange, "Angular velocity around Z; the only axis while separateAxes is false (the Inspector's \"Angular Velocity\").")
                    .Default(new ParticleSystem.MinMaxCurve(Mathf.PI / 4f))
                    .Vector2("range", p => p.System.rotationBySpeed.range, (p, v) => { var m = p.System.rotationBySpeed; m.range = v; },
                        "units/second", 0, null, "Speed range mapped onto the curves (x -> 0, y -> 1; x <= y); ignored by constant angular velocity.")
                    .Axis("separateAxes", new string[0], new[] { "x", "y" })
                    .SameMode("separateAxes", "x", "y", "z")
                    .Rule(check =>
                    {
                        CheckSpeedRange(check);
                        if (check.Has("range") && IsConstantCurve(check.Effective("z")))
                            check.Warn($"{check.PathOf("range")}: range only maps the speed onto Curve or TwoCurves angular velocity; a constant angular velocity ignores it.");
                    });
                return b.Module;
            }

            // ===================== externalForces =====================

            private static ModuleAdapter BuildExternalForces()
            {
                var b = P1Module("externalForces", "ExternalForcesModule", "External Forces: how strongly force fields and wind zones act on the system. The force-field list and influence mask are not writable in this version.")
                    .Bool("enabled", p => p.System.externalForces.enabled, (p, v) => { var m = p.System.externalForces; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Curve("multiplierCurve", p => p.System.externalForces.multiplierCurve, (p, v) => { var m = p.System.externalForces; m.multiplierCurve = v; },
                        "multiplier of the external force", Lifetime, "Scales the external forces; a curve is applied over the lifetime of each particle (its multiplier is Unity's \"multiplier\").", min: 0)
                    .Enum("influenceFilter", p => p.System.externalForces.influenceFilter, (p, v) => { var m = p.System.externalForces; m.influenceFilter = v; },
                        "Which force fields affect the system. Only LayerMask is writable here: List and LayerMaskAndList need the force-field list, which this version cannot write.",
                        ParticleSystemGameObjectFilter.LayerMask)
                    .ReadOnlyInt("influenceCount", p => p.System.externalForces.influenceCount,
                        "The force-field list is not writable in this version.", "Number of force fields in the influence list.");
                return b.Module;
            }

            // ===================== noise =====================

            private static ModuleAdapter BuildNoise()
            {
                var b = ParticleModule("noise", "NoiseModule", "Noise: turbulent movement, with optional effect on rotation and size.")
                    .Bool("enabled", p => p.System.noise.enabled, (p, v) => { var m = p.System.noise; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .Bool("separateAxes", p => p.System.noise.separateAxes, (p, v) => { var m = p.System.noise; m.separateAxes = v; },
                        "Use strengthX/Y/Z and remapX/Y/Z instead of strength and remap.")
                    .Default(false)
                    .Curve("strength", p => p.System.noise.strength, (p, v) => { var m = p.System.noise; m.strength = v; },
                        "units", Lifetime, "Noise strength (while separateAxes is false; stored as strengthX).")
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Curve("strengthX", p => p.System.noise.strengthX, (p, v) => { var m = p.System.noise; m.strengthX = v; },
                        "units", Lifetime, "Noise strength on X (separateAxes only).")
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Curve("strengthY", p => p.System.noise.strengthY, (p, v) => { var m = p.System.noise; m.strengthY = v; },
                        "units", Lifetime, "Noise strength on Y (separateAxes only).")
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Curve("strengthZ", p => p.System.noise.strengthZ, (p, v) => { var m = p.System.noise; m.strengthZ = v; },
                        "units", Lifetime, "Noise strength on Z (separateAxes only).")
                    .Default(new ParticleSystem.MinMaxCurve(1f))
                    .Float("frequency", p => p.System.noise.frequency, (p, v) => { var m = p.System.noise; m.frequency = v; },
                        "1/units", 0.0001, null, "Noise frequency: low is smooth, high is erratic.")
                    .Curve("scrollSpeed", p => p.System.noise.scrollSpeed, (p, v) => { var m = p.System.noise; m.scrollSpeed = v; },
                        "noise field scroll per second", NormalizedTime, "Moves the noise field over time.")
                    .Bool("damping", p => p.System.noise.damping, (p, v) => { var m = p.System.noise; m.damping = v; },
                        "Scale strength with frequency.")
                    .Int("octaveCount", p => p.System.noise.octaveCount, (p, v) => { var m = p.System.noise; m.octaveCount = v; },
                        "octaves", 1, 4, "Layers of noise combined.")
                    .Float("octaveMultiplier", p => p.System.noise.octaveMultiplier, (p, v) => { var m = p.System.noise; m.octaveMultiplier = v; },
                        "ratio", 0, 1, "Strength factor of each further octave.")
                    .Float("octaveScale", p => p.System.noise.octaveScale, (p, v) => { var m = p.System.noise; m.octaveScale = v; },
                        "multiplier", 1, 4, "Frequency factor of each further octave.")
                    .Enum<ParticleSystemNoiseQuality>("quality", p => p.System.noise.quality, (p, v) => { var m = p.System.noise; m.quality = v; },
                        "Noise quality (1D/2D/3D).")
                    .Bool("remapEnabled", p => p.System.noise.remapEnabled, (p, v) => { var m = p.System.noise; m.remapEnabled = v; },
                        "Remap the final noise values with remap / remapX/Y/Z.")
                    .Curve("remap", p => p.System.noise.remap, (p, v) => { var m = p.System.noise; m.remap = v; },
                        "noise value", "normalized noise input (0-1)", "Remap curve (while separateAxes is false; stored as remapX).")
                    .Default(LinearCurve(-1f, 1f))
                    .Curve("remapX", p => p.System.noise.remapX, (p, v) => { var m = p.System.noise; m.remapX = v; },
                        "noise value", "normalized noise input (0-1)", "Remap curve on X (separateAxes only).")
                    .Default(LinearCurve(-1f, 1f))
                    .Curve("remapY", p => p.System.noise.remapY, (p, v) => { var m = p.System.noise; m.remapY = v; },
                        "noise value", "normalized noise input (0-1)", "Remap curve on Y (separateAxes only).")
                    .Default(LinearCurve(-1f, 1f))
                    .Curve("remapZ", p => p.System.noise.remapZ, (p, v) => { var m = p.System.noise; m.remapZ = v; },
                        "noise value", "normalized noise input (0-1)", "Remap curve on Z (separateAxes only).")
                    .Default(LinearCurve(-1f, 1f))
                    .Curve("positionAmount", p => p.System.noise.positionAmount, (p, v) => { var m = p.System.noise; m.positionAmount = v; },
                        "multiplier", Lifetime, "How much the noise moves particles.")
                    .Curve("rotationAmount", p => p.System.noise.rotationAmount, (p, v) => { var m = p.System.noise; m.rotationAmount = v; },
                        "degrees/second", Lifetime, "How much the noise rotates particles.")
                    .Curve("sizeAmount", p => p.System.noise.sizeAmount, (p, v) => { var m = p.System.noise; m.sizeAmount = v; },
                        "multiplier", Lifetime, "How much the noise scales particles.")
                    .Axis("separateAxes", new[] { "strength", "remap" }, new[] { "strengthX", "strengthY", "strengthZ", "remapX", "remapY", "remapZ" })
                    .SameMode("separateAxes", "strengthX", "strengthY", "strengthZ")
                    .SameMode("separateAxes", "remapX", "remapY", "remapZ");
                return b.Module;
            }

            // ===================== customData =====================

            private static readonly string[] CustomDataComponents = { "X", "Y", "Z", "W" };

            private static ModuleAdapter BuildCustomData()
            {
                var b = P1Module("customData", "CustomDataModule", "Custom Data: two per-particle streams, each Disabled, a vector of up to four curves or a colour, read by scripts (GetCustomParticleData) and shaders (custom vertex streams).")
                    .Bool("enabled", p => p.System.customData.enabled, (p, v) => { var m = p.System.customData; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false);
                AddCustomDataStream(b, ParticleSystemCustomData.Custom1, "custom1");
                AddCustomDataStream(b, ParticleSystemCustomData.Custom2, "custom2");
                b.Rule(check =>
                {
                    foreach (var stream in new[] { "custom1", "custom2" })
                    {
                        if (!(check.Effective(stream + "Mode") is ParticleSystemCustomDataMode mode))
                            continue;
                        var inactive = new List<string>();
                        var beyond = new List<string>();
                        if (check.Has(stream + "ComponentCount") && mode != ParticleSystemCustomDataMode.Vector)
                            inactive.Add(stream + "ComponentCount");
                        for (int i = 0; i < CustomDataComponents.Length; i++)
                        {
                            var field = stream + CustomDataComponents[i];
                            if (!check.Has(field))
                                continue;
                            if (mode != ParticleSystemCustomDataMode.Vector)
                                inactive.Add(field);
                            else if (check.Effective(stream + "ComponentCount") is int count && i >= count)
                                beyond.Add(field);
                        }
                        if (check.Has(stream + "Color") && mode != ParticleSystemCustomDataMode.Color)
                            inactive.Add(stream + "Color");

                        if (inactive.Count > 0)
                            check.Warn($"{check.PathOf(inactive[0])}: {string.Join(", ", inactive)} {(inactive.Count > 1 ? "are" : "is")} stored but not used while {stream}Mode is {mode} " +
                                $"(Vector uses {stream}ComponentCount and {stream}X/Y/Z/W, Color uses {stream}Color).");
                        if (beyond.Count > 0)
                            check.Warn($"{check.PathOf(beyond[0])}: {string.Join(", ", beyond)} {(beyond.Count > 1 ? "lie" : "lies")} beyond {stream}ComponentCount ({check.Effective(stream + "ComponentCount")}) and {(beyond.Count > 1 ? "are" : "is")} not used.");
                    }
                });
                return b.Module;
            }

            /// <summary>The flattened fields of one custom data stream: Unity exposes them only as Get/Set methods taking the stream.</summary>
            private static void AddCustomDataStream(ModuleBuilder b, ParticleSystemCustomData stream, string prefix)
            {
                var label = stream.ToString();
                b.Enum<ParticleSystemCustomDataMode>(prefix + "Mode", p => p.System.customData.GetMode(stream), (p, v) => { var m = p.System.customData; m.SetMode(stream, v); },
                    $"What {label} carries: Disabled, a Vector of up to four curves or a Color.")
                    .Default(ParticleSystemCustomDataMode.Disabled);
                b.Int(prefix + "ComponentCount", p => p.System.customData.GetVectorComponentCount(stream), (p, v) => { var m = p.System.customData; m.SetVectorComponentCount(stream, v); },
                    "components", 1, 4, $"How many of {prefix}X/Y/Z/W {label} fills in mode Vector.")
                    .Default(4);
                for (int i = 0; i < CustomDataComponents.Length; i++)
                {
                    int component = i;
                    var name = prefix + CustomDataComponents[i];
                    b.Curve(name, p => p.System.customData.GetVector(stream, component), (p, v) => { var m = p.System.customData; m.SetVector(stream, component, v); },
                        "unitless (script / shader defined)", Lifetime, $"Component {CustomDataComponents[i]} of {label} in mode Vector (used while {prefix}ComponentCount > {i}).");
                }
                b.Gradient(prefix + "Color", p => p.System.customData.GetColor(stream), (p, v) => { var m = p.System.customData; m.SetColor(stream, v); },
                    Lifetime, $"Colour of {label} in mode Color.",
                    ParticleSystemGradientMode.Color, ParticleSystemGradientMode.TwoColors, ParticleSystemGradientMode.Gradient, ParticleSystemGradientMode.TwoGradients);
            }

            // ===================== renderer =====================

            private static readonly ParticleSystemRenderMode[] StretchModes = { ParticleSystemRenderMode.Stretch };

            private static ModuleAdapter BuildRenderer()
            {
                var b = new ModuleBuilder(SectionRenderer, SectionRenderer, "ParticleSystemRenderer", "The ParticleSystemRenderer component: mode, material, sorting, alignment and display parameters.")
                    .Bool("enabled", p => p.Renderer.enabled, (p, v) => p.Renderer.enabled = v, "Whether the renderer draws.")
                    .Default(true)
                    .Enum<ParticleSystemRenderMode>("renderMode", p => p.Renderer.renderMode, (p, v) => p.Renderer.renderMode = v,
                        "How particles are drawn. Mesh needs a mesh.")
                    .Default(ParticleSystemRenderMode.Billboard)
                    .Asset<Material>("material", p => p.Renderer.sharedMaterial, (p, v) => p.Renderer.sharedMaterial = v,
                        "Shared material asset (never an implicit instance); the material asset itself is not modified. null clears it.")
                    .Asset<Mesh>("mesh", p => p.Renderer.mesh, (p, v) => p.Renderer.mesh = v,
                        "Mesh drawn per particle in renderMode Mesh (a mesh list arrives in P1). null clears it.")
                    .Default(null)
                    .Enum<ParticleSystemSortMode>("sortMode", p => p.Renderer.sortMode, (p, v) => p.Renderer.sortMode = v,
                        "Particle draw order within the system.")
                    .Float("sortingFudge", p => p.Renderer.sortingFudge, (p, v) => p.Renderer.sortingFudge = v,
                        "units", null, null, "Bias of the system in transparent sorting; lower draws later (on top).")
                    .SortingLayerName("sortingLayerName", p => p.Renderer.sortingLayerName, (p, v) => p.Renderer.sortingLayerName = v,
                        "Sorting layer (must exist in Tags and Layers).")
                    .Int("sortingOrder", p => p.Renderer.sortingOrder, (p, v) => p.Renderer.sortingOrder = v,
                        "order", short.MinValue, short.MaxValue, "Order within the sorting layer.")
                    .Enum<ParticleSystemRenderSpace>("alignment", p => p.Renderer.alignment, (p, v) => p.Renderer.alignment = v,
                        "Billboard facing: View, World, Local, Facing or Velocity.")
                    .Vector3("pivot", p => p.Renderer.pivot, (p, v) => p.Renderer.pivot = v,
                        "particle sizes", null, null, "Pivot offset in multiples of the particle size.")
                    .Vector3("flip", p => p.Renderer.flip, (p, v) => p.Renderer.flip = v,
                        "ratio", 0, 1, "Fraction of particles flipped on each axis.")
                    .Bool("allowRoll", p => p.Renderer.allowRoll, (p, v) => p.Renderer.allowRoll = v,
                        "Let camera-facing particles roll with the camera.")
                    .Float("minParticleSize", p => p.Renderer.minParticleSize, (p, v) => p.Renderer.minParticleSize = v,
                        "fraction of the viewport", 0, null, "Smallest on-screen size.")
                    .Default(0f)
                    .Float("maxParticleSize", p => p.Renderer.maxParticleSize, (p, v) => p.Renderer.maxParticleSize = v,
                        "fraction of the viewport", 0, null, "Largest on-screen size.")
                    .Default(0.5f)
                    .Float("normalDirection", p => p.Renderer.normalDirection, (p, v) => p.Renderer.normalDirection = v,
                        "ratio", 0, 1, "Billboard lighting normal: 1 faces the camera, 0 points away from the centre.")
                    .Float("cameraVelocityScale", p => p.Renderer.cameraVelocityScale, (p, v) => p.Renderer.cameraVelocityScale = v,
                        "multiplier", null, null, "Stretch from camera movement (renderMode Stretch).")
                    .Float("velocityScale", p => p.Renderer.velocityScale, (p, v) => p.Renderer.velocityScale = v,
                        "multiplier", null, null, "Stretch proportional to speed (renderMode Stretch).")
                    .Float("lengthScale", p => p.Renderer.lengthScale, (p, v) => p.Renderer.lengthScale = v,
                        "multiplier", null, null, "Stretch proportional to size (renderMode Stretch).")
                    .Bool("freeformStretching", p => p.Renderer.freeformStretching, (p, v) => p.Renderer.freeformStretching = v,
                        "Stretch without keeping the camera-facing orientation (renderMode Stretch).")
                    .Bool("rotateWithStretchDirection", p => p.Renderer.rotateWithStretchDirection, (p, v) => p.Renderer.rotateWithStretchDirection = v,
                        "Rotate stretched particles with their direction (renderMode Stretch).")
                    .Enum<ShadowCastingMode>("shadowCastingMode", p => p.Renderer.shadowCastingMode, (p, v) => p.Renderer.shadowCastingMode = v,
                        "Whether particles cast shadows.")
                    .Bool("receiveShadows", p => p.Renderer.receiveShadows, (p, v) => p.Renderer.receiveShadows = v,
                        "Whether particles receive shadows.")
                    .Float("shadowBias", p => p.Renderer.shadowBias, (p, v) => p.Renderer.shadowBias = v,
                        "particle sizes", 0, null, "Shadow offset along the light direction.")
                    .Enum<SpriteMaskInteraction>("maskInteraction", p => p.Renderer.maskInteraction, (p, v) => p.Renderer.maskInteraction = v,
                        "Interaction with Sprite Masks.")
                    .Rule(check =>
                    {
                        var mode = check.Effective("renderMode") as ParticleSystemRenderMode?;
                        bool meshKnown = check.Binding != null || check.Has("mesh");
                        if (mode == ParticleSystemRenderMode.Mesh && meshKnown && check.Effective("mesh") == null &&
                            (check.Has("renderMode") || check.Has("mesh")))
                            check.Error(check.Has("renderMode") ? "renderMode" : "mesh",
                                "renderMode Mesh needs a mesh: send \"mesh\" (e.g. {\"assetPath\": \"Library/unity default resources\", \"name\": \"Cube\"}) in the same patch.");
                        if (check.Has("material") && check.Effective("material") == null)
                            check.Warn($"{check.PathOf("material")}: with no material Unity has nothing to draw the particles with.");
                        foreach (var stretchOnly in new[] { "cameraVelocityScale", "velocityScale", "lengthScale", "freeformStretching", "rotateWithStretchDirection" })
                        {
                            if (check.Has(stretchOnly) && mode.HasValue && !StretchModes.Contains(mode.Value))
                                check.Warn($"{check.PathOf(stretchOnly)}: only has an effect in renderMode Stretch (it is {mode.Value}).");
                        }
                        if ((check.Has("minParticleSize") || check.Has("maxParticleSize")) &&
                            check.Effective("minParticleSize") is float min && check.Effective("maxParticleSize") is float max && min > max)
                            check.Error(check.Has("minParticleSize") ? "minParticleSize" : "maxParticleSize",
                                $"minParticleSize ({min}) must be <= maxParticleSize ({max}).");
                    });
                return b.Module;
            }

            // ===================== subEmitters (P1) =====================

            /// <summary>The module's own toggle; the list is a collection with its own skills, like the bursts of emission.</summary>
            private static ModuleAdapter BuildSubEmitters()
            {
                var b = ParticleModule("subEmitters", "SubEmittersModule", "Sub Emitters: other systems spawned at each particle's birth, collision, death, trigger or manually. The list is read and replaced with its own skills.")
                    .Bool("enabled", p => p.System.subEmitters.enabled, (p, v) => { var m = p.System.subEmitters; m.enabled = v; }, "Whether the module is enabled.")
                    .Default(false)
                    .ReadOnlyInt("subEmittersCount", p => StoredSubEmitterCount(p.System), "The list is written with particle (action='set_sub_emitters').", "Number of sub-emitter entries, broken ones included (as the Inspector lists them).")
                    .Collection("subEmitters", "particle:get_sub_emitters", "particle:set_sub_emitters", p => StoredSubEmitterCount(p.System))
                    .Rule(check =>
                    {
                        if (check.Requested("enabled", out var enabled) && enabled is bool on && on && check.Binding != null && StoredSubEmitterCount(check.Binding.System) == 0)
                            check.Warn($"{check.PathOf("enabled")}: the module is enabled with an empty list; set the list with particle (action='set_sub_emitters').");
                    });
                b.Module.Phase = "P1";
                return b.Module;
            }
        }
    }
}
#endif

// Producer:Betsy
