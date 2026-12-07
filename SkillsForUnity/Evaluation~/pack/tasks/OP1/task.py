"""A live click and a subsequent keyboard action confirm a dialog guarded by a decorative overlay."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import PublicTask

SOURCE = """using UnityEngine;
using UnityEngine.InputSystem;

public sealed class EvalConfirmation : MonoBehaviour
{
    public bool clicked;
    public bool confirmed;
    private InputAction confirm;

    private void OnEnable()
    {
        confirm = new InputAction(type: InputActionType.Button, binding: "<Keyboard>/KEY");
        confirm.performed += OnConfirm;
        confirm.Enable();
    }

    private void OnDisable()
    {
        confirm.performed -= OnConfirm;
        confirm.Dispose();
    }

    public void OnClick()
    {
        clicked = true;
    }

    private void OnConfirm(InputAction.CallbackContext context)
    {
        if (clicked)
            confirmed = true;
    }
}
"""


class OP1(PublicTask):
    id = "OP1"
    tier = "standard"
    minutes = 18
    needs_focus = True
    requires = {"pipeline": "URP", "mode": "bypass", "dedicated": True,
                "packages": ["com.unity.ugui", "com.unity.inputsystem"]}

    def build(self, ctx):
        key = ctx.rng.choice(("enter", "space"))
        script = ctx.asset("EvalConfirmation.cs")
        c.write_script(ctx, script, SOURCE.replace("/KEY", "/" + key))
        signal = c.make_object(ctx, "ConfirmationState")
        ctx.c.write("component", action="add", componentType="EvalConfirmation", **V.address(signal))
        events = c.make_object(ctx, "DialogEvents")
        ctx.c.write("component", action="add", componentType="UnityEngine.EventSystems.EventSystem",
                    **V.address(events))
        ctx.c.write("component", action="add", componentType="UnityEngine.InputSystem.UI.InputSystemUIInputModule",
                    **V.address(events))

        c.make_camera(ctx, "DialogCamera", z=-8)
        dialog = V.object_id(ctx.c.write("ui", action="create", type="canvas", name="ConfirmDialog",
                                         renderMode="WorldSpace"))
        ctx.c.write("gameobject", action="set_parent", **V.address(dialog, "child"), **V.address(ctx.root, "parent"))
        ctx.c.write("ui", action="configure", sizeDeltaX=640, sizeDeltaY=360,
                    localPosX=0, localPosY=0, localPosZ=0, localScaleX=0.008, localScaleY=0.008, localScaleZ=0.008,
                    **V.address(dialog))
        ctx.c.write("component", action="set", componentType="Canvas", propertyName="worldCamera",
                    referencePath=ctx.path("DialogCamera"), **V.address(dialog))
        parent = V.address(dialog, "parent")
        button = V.object_id(ctx.c.write("ui", action="create", type="button", name="ConfirmButton", text="Confirm",
                                       height=60, width=220, posX=0, posY=0, **parent))
        blocker = V.object_id(ctx.c.write("ui", action="create", type="panel", name="Tint", r=0.15, g=0.4,
                                        b=0.85, a=0.35, **parent))
        ctx.c.write("unity_event", action="add", componentName="Button", eventName="onClick",
                    methodName="OnClick", targetComponentName="EvalConfirmation",
                    **V.address(signal, "target"), **V.address(button))
        return {"blocker": blocker, "button": button, "signal": signal, "script": script, "key": key}

    def snapshot(self, ctx):
        ref = ctx.handles["blocker"]
        button = ctx.handles["button"]
        image = ctx.probe.ser(ref, "Image") or {}
        return {"data": {"rect": ctx.probe.ser(ref, "RectTransform"), "overlay": V.go_state(ctx.probe, ref),
                         "button": V.go_state(ctx.probe, button), "buttonComponent": ctx.probe.ser(button, "Button"),
                         "color": image.get("m_Color"), "script": ctx.read("script", action="read",
                                                                         scriptPath=ctx.handles["script"])["content"]}}

    def prompt_vars(self, ctx):
        return {"button": ctx.path("ConfirmDialog", "ConfirmButton"), "signal": ctx.path("ConfirmationState"),
                "key": ctx.handles["key"]}

    def answer_schema(self):
        return c.answer_fields(blockedBy="string", key="string", clicked="boolean", confirmed="boolean")


TASK = OP1()

# Producer:Betsy
