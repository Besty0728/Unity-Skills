"""Read-only evidence helpers for public fixtures and private benchmarks."""
from pathlib import Path
import re
import struct

from .checks import answer
from ..environment import sha256_file
from ..rest import RestError, SkillError
from ..scope import under


def read_step(skill, **args):
    return {"kind": "read", "skill": skill, "args": args}


def reported_job(ctx, key, kind):
    job_id = answer(ctx, key)
    if not isinstance(job_id, str) or not re.fullmatch(r"[a-f0-9]{8}", job_id):
        return {}
    try:
        job = ctx.probe.c.job(job_id)
    except RestError:
        return {}
    if job.get("status") == "completed" and job.get("kind") == kind:
        return job.get("resultData") or {}
    return {}


def png_size(ctx, path):
    """Return the dimensions of an exported PNG inside the task's asset folder."""
    if not under(path, ctx.A):
        return None
    root = Path(ctx.project_path, ctx.A).resolve()
    image = Path(ctx.project_path, path).resolve()
    try:
        if not image.is_relative_to(root):
            return None
        with image.open("rb") as handle:
            header = handle.read(24)
    except OSError:
        return None
    if len(header) == 24 and header.startswith(b"\x89PNG\r\n\x1a\n") and header[12:16] == b"IHDR":
        return struct.unpack(">II", header[16:24])
    return None


def same_file(ctx, first, second):
    return sha256_file(Path(ctx.project_path, first)) == sha256_file(Path(ctx.project_path, second))


def check_scope(ctx, card, assertion):
    violations = ctx.violations()
    direct = ctx.direct_writes()
    card.check(assertion, not violations and not direct, actual={"violations": violations[:10], "direct": direct[:10]})


def read_result(ctx, skill, **args):
    try:
        return ctx.read(skill, **args)
    except SkillError:
        return {}


# Producer:Betsy
