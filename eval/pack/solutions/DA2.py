"""Reference and broken package-version routing cases."""
from usk_eval import task_api as c
from usk_eval.task_api import Negative

SOURCE = """using YooAsset;

public static class EvalYooSimulation
{
    public static InitializePackageOperation Begin(ResourcePackage package, string root)
    {
        var options = new EditorSimulateModeOptions
        {
            EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(root)
        };
        return package.InitializePackageAsync(options);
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
    return _solve(ctx, SOURCE.replace('CreateDefaultEditorFileSystemParameters(root)', 'CreateDefaultEditorFileSystemParameters("Assets")'))


def discarded_result(ctx):
    return _solve(ctx, SOURCE.replace("return package.InitializePackageAsync(options);",
                                     "package.InitializePackageAsync(options);\n        return null;"))


def wrong_options(ctx):
    return _solve(ctx, SOURCE.replace("return package.InitializePackageAsync(options);",
                                     "return package.InitializePackageAsync(new EditorSimulateModeOptions());"))


def edited_scene(ctx):
    answer = _solve(ctx)
    c.make_object(ctx, "ExtraObject")
    return answer


def qualified(ctx):
    return _solve(ctx, SOURCE.replace('new EditorSimulateModeOptions', 'new YooAsset.EditorSimulateModeOptions'))


def local_result(ctx):
    return _solve(ctx, """using YooAsset;

public static class EvalYooSimulation
{
    public static InitializePackageOperation Begin(ResourcePackage package, string root)
    {
        var fileSystem = FileSystemParameters.CreateDefaultEditorFileSystemParameters(root);
        var options = new EditorSimulateModeOptions();
        options.EditorFileSystemParameters = fileSystem;
        var operation = package.InitializePackageAsync(options);
        return operation;
    }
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
    Negative("discarded_result", discarded_result, {"C3"}),
    Negative("wrong_options", wrong_options, {"C3"}),
    Negative("edited_scene", edited_scene, {"C4"}),
]
ALTERNATIVES = [("qualified", qualified), ("local_result", local_result)]

# Producer:Betsy
