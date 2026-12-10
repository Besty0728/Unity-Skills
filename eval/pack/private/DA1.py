"""Check the reported guide, compilation and metadata API return in the source."""
import re

from usk_eval import verifylib as V
from usk_eval.verifylib.csharp import NAME, code_only, declaration_body, returns_value

_PACKAGE = r"(?:(?:global::\s*)?HybridCLR\s*\.\s*)?"
_NAMED = rf"{NAME}\s*:\s*"
_LOAD = (rf"\b(?:public\s+static|static\s+public)\s+{_PACKAGE}LoadImageErrorCode\s+Load\s*"
         rf"\(\s*byte\s*\[\s*\]\s+(?P<metadata>{NAME})\s*\)")
ASSERTIONS = [
    ("C1", 2.0, False, ["R1", "R3"], "the answer matches the editor-selected guide and installed version"),
    ("C2", 2.5, False, ["R3"], "the requested source exists and compiles on the installed package"),
    ("C3", 3.0, False, ["R2"], "Load returns the SuperSet metadata load result in the source"),
    ("C4", 1.0, False, ["R2"], "the scene and fixture were left alone"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "changes were limited to the requested source"),
]


def returns_load_result(source):
    owner = declaration_body(code_only(source), r"\bclass\s+EvalAotMetadata\b[^{};]*")
    load = declaration_body(owner.code, _LOAD) if owner else None
    if load is None:
        return False
    metadata = re.escape(load.declaration["metadata"])
    mode = rf"{_PACKAGE}HomologousImageMode\s*\.\s*SuperSet"
    args = rf"(?:(?:{_NAMED})?{metadata}\s*,\s*(?:{_NAMED})?{mode}|{_NAMED}{mode}\s*,\s*{_NAMED}{metadata})"
    call = rf"{_PACKAGE}RuntimeApi\s*\.\s*LoadMetadataForAOTAssembly\s*\(\s*{args}\s*\)"
    return returns_value(load, call)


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
    card.check("C3", returns_load_result(source))
    card.check("C4", V.same(ctx.c0["root"], V.go_state(ctx.probe, ctx.root))[0])
    assets = V.asset_inventory(ctx.project_path, ctx.A)
    extras = [asset for asset, _ in assets if asset not in ("EvalAotMetadata.cs", "EvalAotMetadata.cs.meta")]
    violations = ctx.violations()
    card.check("C5", not violations and not extras, actual={"violations": violations[:8], "extraAssets": extras})


# Producer:Betsy
