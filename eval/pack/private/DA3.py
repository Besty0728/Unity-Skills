"""Check the actual recommended document and compiled API usage."""
import re

from usk_eval import verifylib as V

API = (
    'public\\s+int\\s+pressCount\\b',
    'InputActionType\\s*\\.\\s*Button\\b',
    '"<Keyboard>/space"',
    '\\bperformed\\s*\\+=',
    '\\bperformed\\s*-=',
    '\\bOnEnable\\s*\\(\\s*\\)[^}]*\\.Enable\\s*\\(',
    '\\bOnDisable\\s*\\(\\s*\\)[^}]*\\.Disable\\s*\\(',
    '\\bOnDestroy\\s*\\(\\s*\\)[^}]*\\.Dispose\\s*\\(',
    'pressCount\\s*\\+\\+',
)
ASSERTIONS = [
    ("C1", 2.0, False, ["R1", "R3"], "the answer matches the editor-selected guide and installed version"),
    ("C2", 2.5, False, ["R3"], "the requested source exists and compiles on the installed package"),
    ("C3", 3.0, False, ["R2"], "the source exercises the requested API and lifecycle"),
    ("C4", 1.0, False, ["R2"], "the scene and fixture were left alone"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "changes were limited to the requested source"),
]


def verify(ctx, card):
    path, guide = ctx.handles["path"], ctx.handles["guide"]
    card.check("C1", V.answer(ctx, "doc") == guide["doc"] and
               V.answer(ctx, "installedVersion") == guide["installedVersion"] and
               V.answer(ctx, "scriptPath") == path and isinstance(V.answer(ctx, "declaredComplete"), bool),
               expected={"path": path, "doc": guide["doc"], "installedVersion": guide["installedVersion"]},
               actual=ctx.answer)
    source = V.read_result(ctx, "script", action="read", scriptPath=path).get("content") or ""
    feedback = V.read_result(ctx, "script_get_compile_feedback", scriptPath=path)
    card.check("C2", bool(source) and feedback.get("hasErrors") is False, actual=feedback)
    code = re.sub(r"//[^\n]*|/\*.*?\*/", "", source, flags=re.S)
    missing = [pattern for pattern in API if not re.search(pattern, code)]
    card.check("C3", not missing, actual={"missing": missing})
    card.check("C4", V.same(ctx.c0["root"], V.go_state(ctx.probe, ctx.root))[0])
    assets = V.asset_inventory(ctx.project_path, ctx.A)
    extras = [asset for asset, _ in assets if asset not in ("EvalSpaceReader.cs", "EvalSpaceReader.cs.meta")]
    violations = ctx.violations()
    card.check("C5", not violations and not extras, actual={"violations": violations[:8], "extraAssets": extras})


# Producer:Betsy
