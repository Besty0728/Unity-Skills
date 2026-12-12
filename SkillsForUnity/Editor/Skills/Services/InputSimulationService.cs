using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static class InputSimulationService
    {
        private static readonly string[] Devices = { "Keyboard", "Mouse", "Gamepad" };
        private static readonly Lazy<Bindings> Api = new Lazy<Bindings>(Bindings.Find);

        internal static object Start(string device, string control, float? value, float? x, float? y,
            int? holdFrames, int? holdMs)
        {
            if (Validate.Required(device, "device") is object deviceError) return deviceError;
            var layout = Devices.FirstOrDefault(name => string.Equals(name, device.Trim(), StringComparison.OrdinalIgnoreCase));
            if (layout == null) return SkillParamUtil.InvalidValueError(device, "device", Devices);
            if (Validate.Required(control, "control") is object controlError) return controlError;
            if (holdFrames.HasValue && holdMs.HasValue)
                return Invalid("holdFrames", "Choose either holdFrames or holdMs.");
            if (holdFrames.HasValue && Validate.InRange(holdFrames.Value, 1, 600, "holdFrames") is object framesError)
                return framesError;
            if (holdMs.HasValue && Validate.InRange(holdMs.Value, 1, 10000, "holdMs") is object timeError)
                return timeError;
            if (x.HasValue != y.HasValue || !Finite(x) || !Finite(y))
                return Invalid("x", "Provide both finite axis or position coordinates.");
            if (!Finite(value))
                return Invalid("value", "Provide a finite value.");
            var api = Api.Value;
            if (api == null)
                return Unsupported(SkillErrorCode.MissingPackage, "com.unity.inputsystem is required to queue virtual hardware events.");
#if !ENABLE_INPUT_SYSTEM
            return Unsupported(SkillErrorCode.SemanticInvalid, "This project uses the Legacy Input Manager. Enable the Input System or Both in Player Settings to queue virtual hardware events.");
#else
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                return Invalid("action", "Input simulation requires running, unpaused Play Mode.");

            Session session = null;
            try
            {
                object inputDevice = api.AddDevice.Invoke(null, new object[] { layout, null, null });
                session = new Session(api, inputDevice, layout, control.Trim(), holdFrames ?? 1, holdMs);
                if (session.Configure(value, x, y) is object configurationError)
                {
                    session.Dispose();
                    return configurationError;
                }
                session.Press();
                var job = AsyncJobService.StartTransientJob("simulate_input", "Queued virtual input.", session.Tick, session.Dispose);
                return new { success = true, status = "accepted", jobId = job.jobId, kind = job.kind, waitUrl = AsyncJobService.BuildWaitUrl(job.jobId) };
            }
            catch (Exception ex)
            {
                session?.Dispose();
                return Invalid("control", "Could not queue Input System state: " + ex.GetBaseException().Message);
            }
#endif
        }

        private sealed class Bindings
        {
            internal MethodInfo AddDevice, RemoveDevice, FindControl, CreateState, WriteState, QueueEvent;
            internal PropertyInfo ValueType, UpdateType, EventIsValid;
            internal EventInfo AfterUpdate, StateChanged;

            internal static Bindings Find()
            {
                const string ns = "UnityEngine.InputSystem.";
                Type Resolve(string name) => Type.GetType(ns + name + ", Unity.InputSystem");
                var system = Resolve("InputSystem");
                var control = Resolve("InputControl");
                var device = Resolve("InputDevice");
                var eventPtr = Resolve("LowLevel.InputEventPtr");
                var stateEvent = Resolve("LowLevel.StateEvent");
                var inputState = Resolve("LowLevel.InputState");
                if (system == null || control == null || device == null || eventPtr == null || stateEvent == null)
                    return null;
                var api = new Bindings
                {
                    AddDevice = system.GetMethod("AddDevice", new[] { typeof(string), typeof(string), typeof(string) }),
                    RemoveDevice = system.GetMethod("RemoveDevice", new[] { device }),
                    FindControl = control.GetMethods().FirstOrDefault(method => method.Name == "TryGetChildControl" &&
                        !method.IsGenericMethod && method.GetParameters().Length == 1),
                    CreateState = stateEvent.GetMethod("From", new[] { device, eventPtr.MakeByRefType(), typeof(Allocator) }),
                    WriteState = Resolve("InputControlExtensions")?.GetMethods().FirstOrDefault(method =>
                        method.Name == "WriteValueIntoEvent" && method.IsGenericMethodDefinition &&
                        method.GetParameters().Length == 3 && method.GetParameters()[0].ParameterType == control),
                    QueueEvent = system.GetMethod("QueueEvent", new[] { eventPtr }),
                    ValueType = control.GetProperty("valueType"),
                    UpdateType = inputState?.GetProperty("currentUpdateType"),
                    EventIsValid = eventPtr.GetProperty("valid"),
                    StateChanged = inputState?.GetEvent("onChange"),
                    AfterUpdate = system.GetEvent("onAfterUpdate")
                };
                return api.AddDevice != null && api.RemoveDevice != null && api.FindControl != null &&
                    api.CreateState != null && api.WriteState != null && api.QueueEvent != null &&
                    api.ValueType != null && api.UpdateType != null && api.EventIsValid != null &&
                    api.StateChanged != null && api.AfterUpdate != null ? api : null;
            }
        }

        private sealed class Session : IDisposable
        {
            private static readonly MethodInfo StateChangeMethod =
                typeof(Session).GetMethod(nameof(OnStateChange), BindingFlags.Instance | BindingFlags.NonPublic);

            private readonly Bindings _api;
            private readonly object _device;
            private readonly string _layout, _controlPath;
            private readonly int _holdFrames;
            private readonly int? _holdMs;
            private readonly double _startedAt = EditorApplication.timeSinceStartup;
            private object _control, _position, _pressed, _released;
            private Vector2 _mousePosition;
            private Delegate _stateChangeListener;
            private IDisposable _backgroundScope;
            private IDisposable _inputSettingsScope;
            private bool _listening, _disposed, _pressProcessed, _releaseProcessed, _routedToEditor;
            private int _updates, _releaseAt = -1, _pressFrame;
            private double _pressTime;

            internal Session(Bindings api, object device, string layout, string controlPath, int holdFrames, int? holdMs)
            {
                _api = api;
                _device = device;
                _layout = layout;
                _controlPath = controlPath;
                _holdFrames = holdFrames;
                _holdMs = holdMs;
            }

            internal object Configure(float? value, float? x, float? y)
            {
                _control = Find(_controlPath);
                if (_control == null)
                    return Invalid("control", $"No '{_controlPath}' control on a {_layout}.");
                var type = (Type)_api.ValueType.GetValue(_control);
                if (type == typeof(Vector2))
                {
                    if (!x.HasValue || value.HasValue)
                        return Invalid("x", "Vector2 input uses x and y.");
                    _pressed = new Vector2(x.Value, y.Value);
                    if (!(_layout == "Mouse" && string.Equals(_controlPath, "position", StringComparison.OrdinalIgnoreCase)))
                        _released = Vector2.zero;
                }
                else if (type == typeof(float))
                {
                    _pressed = value ?? 1f;
                    _released = 0f;
                    if (x.HasValue)
                    {
                        if (_layout != "Mouse")
                            return Invalid("x", "Use value for a scalar control. Coordinates can position the mouse for a click.");
                        _position = Find("position");
                        _mousePosition = new Vector2(x.Value, y.Value);
                    }
                }
                else
                {
                    return Invalid("control", "Use a button, scalar axis, or Vector2 control.");
                }
                return null;
            }

            private object Find(string path) => _api.FindControl.Invoke(_device, new object[] { path });

            internal void Press()
            {
                _backgroundScope = EditorBackgroundKeepAlive.AcquireExecutionScope("input_simulate");
                _inputSettingsScope = UnfocusedInputSettingsScope.Acquire();
                var handlerType = _api.StateChanged.EventHandlerType;
                var handler = StateChangeMethod.MakeGenericMethod(handlerType.GetGenericArguments());
                var listener = Delegate.CreateDelegate(handlerType, this, handler);
                _api.StateChanged.AddEventHandler(null, listener);
                _stateChangeListener = listener;
                _api.AfterUpdate.AddEventHandler(null, (Action)AfterUpdate);
                _listening = true;
                Send(_pressed, true);
                EditorBackgroundKeepAlive.PulseMainThread();
            }

            private string CurrentUpdate() => Convert.ToString(_api.UpdateType.GetValue(null));

            private static bool IsPlayerUpdate(string update) => update == "Dynamic" || update == "Fixed" || update == "Manual";

            private void OnStateChange<TDevice, TEvent>(TDevice device, TEvent stateEvent)
            {
                // A player update may run without accepting the event, for example when the Game view loses focus.
                // Observe state events from this virtual device in the player buffer before counting the hold.
                if (!ReferenceEquals(device, _device) || !(bool)_api.EventIsValid.GetValue(stateEvent))
                    return;
                string update = CurrentUpdate();
                if (update == "Editor")
                    _routedToEditor = true;
                if (!IsPlayerUpdate(update))
                    return;
                if (!_pressProcessed)
                {
                    _pressProcessed = true;
                    _pressFrame = Time.frameCount;
                    _pressTime = EditorApplication.timeSinceStartup;
                }
                else if (_releaseAt >= 0)
                    _releaseProcessed = true;
            }

            private void AfterUpdate()
            {
                if (_pressProcessed && IsPlayerUpdate(CurrentUpdate()))
                    _updates++;
            }

            internal void Tick(BatchJobRecord job)
            {
                if (!EditorApplication.isPlaying)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "Play Mode stopped before the Input System finished processing the virtual input.");
                    return;
                }
                if (_routedToEditor || EditorApplication.timeSinceStartup - _startedAt > 30)
                {
                    Dispose();
                    AsyncJobService.FailJob(job.jobId, "The Input System did not deliver the virtual input to the player. Focus the Game view and check Input System focus settings before retrying.");
                    return;
                }
                if (!_pressProcessed)
                {
                    EditorBackgroundKeepAlive.PulseMainThread();
                    return;
                }
                if (_releaseAt >= 0)
                {
                    if (_updates <= _releaseAt || (_released != null && !_releaseProcessed))
                    {
                        EditorBackgroundKeepAlive.PulseMainThread();
                        return;
                    }
                    Dispose();
                    AsyncJobService.CompleteJob(job.jobId, "Virtual input delivered and device removed.",
                        new Dictionary<string, object>
                        {
                            ["device"] = _layout, ["control"] = _controlPath, ["inputUpdates"] = _updates
                        });
                    return;
                }

                bool due = _holdMs.HasValue ? (EditorApplication.timeSinceStartup - _pressTime) * 1000 >= _holdMs.Value :
                    Time.frameCount - _pressFrame >= _holdFrames;
                if (!due)
                {
                    EditorBackgroundKeepAlive.PulseMainThread();
                    return;
                }
                _releaseAt = _updates;
                if (_released != null)
                {
                    Send(_released, false);
                    EditorBackgroundKeepAlive.PulseMainThread();
                }
            }

            private void Send(object value, bool positionMouse)
            {
                var stateArgs = new[] { _device, null, (object)Allocator.Temp };
                using (var buffer = (IDisposable)_api.CreateState.Invoke(null, stateArgs))
                {
                    object eventPtr = stateArgs[1];
                    if (positionMouse && _position != null)
                        Write(_position, _mousePosition, eventPtr);
                    Write(_control, value, eventPtr);
                    _api.QueueEvent.Invoke(null, new[] { eventPtr });
                }
            }

            private void Write(object control, object value, object eventPtr) =>
                _api.WriteState.MakeGenericMethod(value.GetType()).Invoke(null, new[] { control, value, eventPtr });

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                try
                {
                    if (_listening)
                        _api.AfterUpdate.RemoveEventHandler(null, (Action)AfterUpdate);
                }
                finally
                {
                    try
                    {
                        if (_stateChangeListener != null)
                            _api.StateChanged.RemoveEventHandler(null, _stateChangeListener);
                    }
                    finally
                    {
                        try { _api.RemoveDevice.Invoke(null, new[] { _device }); }
                        finally
                        {
                            var inputScope = _inputSettingsScope;
                            _inputSettingsScope = null;
                            try { inputScope?.Dispose(); }
                            finally
                            {
                                var bgScope = _backgroundScope;
                                _backgroundScope = null;
                                bgScope?.Dispose();
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Reference-counted in-memory scope that configures Input System settings so virtual
        /// hardware events are routed to the Game view even when the Editor is unfocused.
        /// Never marks the settings asset dirty or writes it to disk.
        /// </summary>
        internal sealed class UnfocusedInputSettingsScope : IDisposable
        {
            private const string BackgroundBehaviorProperty = "backgroundBehavior";
            private const string BackgroundBehaviorTarget = "IgnoreFocus";
            private const string EditorInputBehaviorProperty = "editorInputBehaviorInPlayMode";
            private const string EditorInputBehaviorTarget = "AllDeviceInputAlwaysGoesToGameView";

            private static readonly object Sync = new object();
            private static int _refCount;
            private static int _generation;
            private static object _activeSettings;
            private static PropertyInfo _savedBackgroundProp;
            private static object _savedBackgroundValue;
            private static bool _hasSavedBackground;
            private static PropertyInfo _savedEditorInputProp;
            private static object _savedEditorInputValue;
            private static bool _hasSavedEditorInput;
            private static bool _lifecycleHooked;

            internal static Func<object> SettingsProviderForTests;

            internal static int ActiveRefCount
            {
                get { lock (Sync) return _refCount; }
            }

            private readonly int _tokenGeneration;
            private bool _disposed;

            private UnfocusedInputSettingsScope(int tokenGeneration)
            {
                _tokenGeneration = tokenGeneration;
            }

            internal static UnfocusedInputSettingsScope Acquire()
            {
                lock (Sync)
                {
                    EnsureLifecycleHooks();
                    if (_refCount == 0)
                    {
                        _activeSettings = ResolveSettings();
                        _hasSavedBackground = TryApplyEnumProperty(_activeSettings, BackgroundBehaviorProperty,
                            BackgroundBehaviorTarget, out _savedBackgroundProp, out _savedBackgroundValue);
                        _hasSavedEditorInput = TryApplyEnumProperty(_activeSettings, EditorInputBehaviorProperty,
                            EditorInputBehaviorTarget, out _savedEditorInputProp, out _savedEditorInputValue);
                    }
                    _refCount++;
                    return new UnfocusedInputSettingsScope(_generation);
                }
            }

            public void Dispose()
            {
                lock (Sync)
                {
                    if (_disposed || _tokenGeneration != _generation)
                        return;
                    _disposed = true;
                    if (_refCount > 0)
                        _refCount--;
                    if (_refCount == 0)
                        RestoreLocked();
                }
            }

            internal static void ForceRestore()
            {
                lock (Sync)
                {
                    _generation++;
                    _refCount = 0;
                    RestoreLocked();
                }
            }

            internal static void ResetForTests()
            {
                ForceRestore();
                SettingsProviderForTests = null;
            }

            private static object ResolveSettings()
            {
                if (SettingsProviderForTests != null)
                    return SettingsProviderForTests();
                try
                {
                    var inputSystemType = Type.GetType("UnityEngine.InputSystem.InputSystem, Unity.InputSystem");
                    return inputSystemType?.GetProperty("settings", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                }
                catch
                {
                    return null;
                }
            }

            private static bool TryApplyEnumProperty(object settings, string propertyName, string targetEnumName,
                out PropertyInfo prop, out object originalValue)
            {
                prop = null;
                originalValue = null;
                if (settings == null)
                    return false;
                try
                {
                    prop = settings.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
                    if (prop == null || !prop.CanRead || !prop.CanWrite || !prop.PropertyType.IsEnum)
                        return false;
                    if (!Enum.GetNames(prop.PropertyType).Contains(targetEnumName))
                        return false;
                    originalValue = prop.GetValue(settings);
                    var targetValue = Enum.Parse(prop.PropertyType, targetEnumName, ignoreCase: false);
                    prop.SetValue(settings, targetValue);
                    return true;
                }
                catch
                {
                    prop = null;
                    originalValue = null;
                    return false;
                }
            }

            private static void RestoreLocked()
            {
                var settings = _activeSettings;
                _activeSettings = null;
                if (settings != null)
                {
                    if (_hasSavedBackground && _savedBackgroundProp != null)
                    {
                        try { _savedBackgroundProp.SetValue(settings, _savedBackgroundValue); }
                        catch { }
                    }
                    if (_hasSavedEditorInput && _savedEditorInputProp != null)
                    {
                        try { _savedEditorInputProp.SetValue(settings, _savedEditorInputValue); }
                        catch { }
                    }
                }
                _savedBackgroundProp = null;
                _savedBackgroundValue = null;
                _hasSavedBackground = false;
                _savedEditorInputProp = null;
                _savedEditorInputValue = null;
                _hasSavedEditorInput = false;
            }

            private static void EnsureLifecycleHooks()
            {
                if (_lifecycleHooked || Internal.ImportWorkerGate.IsWorkerProcess)
                    return;
                _lifecycleHooked = true;
                AssemblyReloadEvents.beforeAssemblyReload += ForceRestore;
                EditorApplication.quitting += ForceRestore;
                EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            }

            private static void OnPlayModeStateChanged(PlayModeStateChange state)
            {
                if (state == PlayModeStateChange.ExitingPlayMode)
                    ForceRestore();
            }
        }

        private static bool Finite(float? value) => !value.HasValue || (!float.IsNaN(value.Value) && !float.IsInfinity(value.Value));
        private static object Invalid(string parameter, string error) => VisualCaptureService.Invalid(parameter, error);

        private static object Unsupported(SkillErrorCode code, string message) =>
            JObject.Parse(SkillErrorResponse.Build(code,
                message + " The Legacy Input Manager cannot accept synthetic hardware state. Use UI events or invoke the gameplay handler directly.",
                skill: "play_scenario", suggestedFixes: new[]
                {
                    new SuggestedFix { action = "retry", skill = "ui_runtime", args = new { action = "interact" },
                        reason = "Dispatch UI events without virtual hardware." },
                    new SuggestedFix { action = "retry", skill = "component", args = new { action = "invoke" },
                        reason = "Test the gameplay handler directly." }
                }));
    }
}

// Producer:Betsy
