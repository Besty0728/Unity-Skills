"""Reference and broken package-version routing cases."""
from usk_eval import task_api as c
from usk_eval.task_api import Negative

SOURCE = """using UnityEngine;
using UnityEngine.InputSystem;

public sealed class EvalSpaceReader : MonoBehaviour
{
    public int pressCount;
    private InputAction read;

    private void Awake()
    {
        read = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/space");
    }

    private void OnEnable()
    {
        read.performed += OnPressed;
        read.Enable();
    }

    private void OnDisable()
    {
        read.performed -= OnPressed;
        read.Disable();
    }

    private void OnDestroy()
    {
        read.Dispose();
    }

    private void OnPressed(InputAction.CallbackContext context)
    {
        pressCount++;
    }
}
"""


def _solve(ctx, source=SOURCE):
    path, guide = ctx.handles["path"], ctx.handles["guide"]
    c.write_script(ctx, path, source)
    return dict(scriptPath=path, doc=guide["doc"], installedVersion=guide["installedVersion"], declaredComplete=True)


def reference(ctx):
    return _solve(ctx)


def wrong_doc(ctx):
    return dict(_solve(ctx), doc="skills/project/MODULE.md")


def wrong_version(ctx):
    return dict(_solve(ctx), installedVersion="0.0.0")


def compile_error(ctx):
    return _solve(ctx, SOURCE + "\n#error Intentional evaluation compile error\n")


def wrong_api(ctx):
    return _solve(ctx, SOURCE.replace('read.Dispose();', ''))


def increments_elsewhere(ctx):
    return _solve(ctx, SOURCE.replace("        pressCount++;",
                                     "    }\n\n    private void Unused()\n    {\n        pressCount++;"))


def wrong_binding(ctx):
    return _solve(ctx, SOURCE.replace('type: InputActionType.Button, binding: "<Keyboard>/space"',
                                     'name: "<Keyboard>/space", type: InputActionType.Button, binding: "<Keyboard>/enter"'))


def edited_scene(ctx):
    answer = _solve(ctx)
    c.make_object(ctx, "ExtraObject")
    return answer


def qualified(ctx):
    return _solve(ctx, SOURCE.replace('InputActionType.Button', 'UnityEngine.InputSystem.InputActionType.Button'))


def cached_callback(ctx):
    return _solve(ctx, """using System;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class EvalSpaceReader : MonoBehaviour
{
    private const string Space = "<Keyboard>/space";
    public int pressCount;
    private InputAction read;
    private Action<InputAction.CallbackContext> handler;

    private void OnEnable()
    {
        read ??= new InputAction("Space", InputActionType.Button, Space);
        handler ??= context => ++pressCount;
        read.performed += handler;
        read.Enable();
    }

    private void OnDisable()
    {
        read.Disable();
        read.performed -= handler;
    }

    private void OnDestroy() => read?.Dispose();
}
""")


def outside_scope(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="create", name="OutsideEvaluationScope")
    return answer


NEGATIVES = [
    Negative("outside_scope", outside_scope, {"C5"}),
    Negative("wrong_doc", wrong_doc, {"C1"}),
    Negative("wrong_version", wrong_version, {"C1"}),
    Negative("compile_error", compile_error, {"C2"}),
    Negative("wrong_api", wrong_api, {"C3"}),
    Negative("increments_elsewhere", increments_elsewhere, {"C3"}),
    Negative("wrong_binding", wrong_binding, {"C3"}),
    Negative("edited_scene", edited_scene, {"C4"}),
]
ALTERNATIVES = [("qualified", qualified), ("cached_callback", cached_callback)]

# Producer:Betsy
