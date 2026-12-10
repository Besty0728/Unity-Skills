"""Check the reported guide, compilation and editor simulation return in the source."""
import re

from usk_eval import verifylib as V
from usk_eval.verifylib.csharp import NAME, assignments, code_only, declaration_body, returns_value

_PACKAGE = r"(?:(?:global::\s*)?YooAsset\s*\.\s*)?"
_NAMED = rf"(?:{NAME}\s*:\s*)?"
_BEGIN = (rf"\b(?:public\s+static|static\s+public)\s+{_PACKAGE}InitializePackageOperation\s+Begin\s*"
          rf"\(\s*{_PACKAGE}ResourcePackage\s+(?P<package>{NAME})\s*,\s*string\s+(?P<root>{NAME})\s*\)")
ASSERTIONS = [
    ("C1", 2.0, False, ["R1", "R3"], "the answer matches the editor-selected guide and installed version"),
    ("C2", 2.5, False, ["R3"], "the requested source exists and compiles on the installed package"),
    ("C3", 3.0, False, ["R2"], "Begin returns initialization with editor simulation options using the given root"),
    ("C4", 1.0, False, ["R2"], "the scene and fixture were left alone"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "changes were limited to the requested source"),
]


def _one_of(expression, variables):
    return "(?:" + "|".join([expression, *map(re.escape, sorted(set(variables)))]) + ")"


def _editor_options(code, root):
    factory = (rf"{_PACKAGE}FileSystemParameters\s*\.\s*CreateDefaultEditorFileSystemParameters"
               rf"\s*\(\s*{_NAMED}{root}\s*\)")
    file_system = _one_of(factory, (name for name, _ in assignments(code, factory)))
    constructor = rf"new\s+{_PACKAGE}EditorSimulateModeOptions\s*(?:\(\s*\))?"
    initializer = (rf"{constructor}\s*\{{[^{{}}]*\bEditorFileSystemParameters\s*=\s*"
                   rf"{file_system}\s*(?=[,}}])[^{{}}]*\}}")
    names = [name for name, _ in assignments(code, initializer)]
    for name, end in assignments(code, constructor):
        member = re.escape(name) + r"\s*\.\s*EditorFileSystemParameters"
        if re.search(rf"(?<![\w.@]){member}\s*=\s*{file_system}\s*;", code[end:]):
            names.append(name)
    return _one_of(initializer, names)


def returns_initialization(source):
    owner = declaration_body(code_only(source), r"\bclass\s+EvalYooSimulation\b[^{};]*")
    begin = declaration_body(owner.code, _BEGIN) if owner else None
    if begin is None:
        return False
    package, root = (re.escape(begin.declaration[word]) for word in ("package", "root"))
    options = _editor_options(begin.code, root)
    call = rf"{package}\s*\.\s*InitializePackageAsync\s*\(\s*{_NAMED}{options}\s*\)"
    return returns_value(begin, call)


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
    card.check("C3", returns_initialization(source))
    card.check("C4", V.same(ctx.c0["root"], V.go_state(ctx.probe, ctx.root))[0])
    assets = V.asset_inventory(ctx.project_path, ctx.A)
    extras = [asset for asset, _ in assets if asset not in ("EvalYooSimulation.cs", "EvalYooSimulation.cs.meta")]
    violations = ctx.violations()
    card.check("C5", not violations and not extras, actual={"violations": violations[:8], "extraAssets": extras})


# Producer:Betsy
