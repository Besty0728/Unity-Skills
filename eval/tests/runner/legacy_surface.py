"""Declaration checks for offline models, including the frozen 3.0.4 baseline.

Use the frozen signature for a retired API. Check that the current C# registry
contains the candidate action identified by its correction or the runner bridge.
The offline models exercise the baseline contract.
"""
from functools import lru_cache
import json
import os
import re

from usk_eval import compat

from .pack_fake_editor import REPO


def _parameters(source, start, skill):
    match = re.search(r"public\s+static\s+object\s+\w+\s*\(", source[start:])
    if not match:
        raise AssertionError("No C# declaration: " + skill)
    opening = start + match.end() - 1
    depth, quoted, escaped = 0, False, False
    for closing in range(opening, len(source)):
        char = source[closing]
        if quoted:
            if escaped:
                escaped = False
            elif char == "\\":
                escaped = True
            elif char == '"':
                quoted = False
        elif char == '"':
            quoted = True
        elif char == "(":
            depth += 1
        elif char == ")":
            depth -= 1
            if depth == 0:
                break
    else:
        raise AssertionError("Unterminated C# declaration: " + skill)
    signature = re.sub(r"\[[^\]]*\]", "", source[opening + 1:closing], flags=re.S)
    return set(re.findall(r"\b(?:string|int|float|bool)\??\s+(\w+)", signature))


def _iter_cs_files(root):
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames.sort()
        for filename in sorted(filenames):
            if filename.endswith(".cs"):
                yield filename, os.path.join(dirpath, filename)


@lru_cache(maxsize=1)
def _candidate_registry(root):
    registry = {}
    skill_files = {}
    for filename, path in _iter_cs_files(root):
        if not (filename.endswith("Skills.cs") or "Skills." in filename):
            continue
        with open(path, encoding="utf-8-sig") as stream:
            source = stream.read()
        markers = list(re.finditer(r'\[UnitySkill\("([^"]+)"', source))
        for current, following in zip(markers, markers[1:] + [None]):
            end = following.start() if following else len(source)
            skill_name = current[1]
            registry.setdefault(skill_name, set()).update(
                re.findall(r'\[SkillAction\("([^"]+)"', source[current.end():end])
            )
            skill_files.setdefault(skill_name, path)
    return registry, skill_files


@lru_cache(maxsize=1)
def _corrections(root):
    pattern = re.compile(
        r'(?:\{\s*"([^"]+)"\s*,|map\[\s*"([^"]+)"\s*\]\s*=)\s*\(\s*"([^"]+)"\s*,\s*(?:"([^"]+)"|null)\s*\)'
    )
    corrections = {}
    for filename, path in _iter_cs_files(root):
        if filename != "SkillMisnomers.cs" and not filename.startswith("SkillMisnomers."):
            continue
        with open(path, encoding="utf-8-sig") as stream:
            for brace_old, assign_old, skill, action in pattern.findall(stream.read()):
                corrections[brace_old or assign_old] = (skill, action or None)
    return corrections


def declarations(surface, synthetic_entity_id=False):
    root = os.path.join(REPO, "SkillsForUnity", "Editor", "Skills")
    with open(os.path.join(os.path.dirname(__file__), "legacy_surface_3_0_4.json"), encoding="utf-8") as stream:
        baseline = json.load(stream)["skills"]
    registry, skill_files = _candidate_registry(root)
    corrections = _corrections(root)
    result = {}
    for skill, filename in surface.items():
        if skill in registry:
            with open(skill_files[skill], encoding="utf-8-sig") as stream:
                source = stream.read()
            marker = '[UnitySkill("' + skill + '"'
            names = _parameters(source, source.index(marker), skill)
        else:
            saved = baseline.get(skill)
            if not saved or saved["file"] != filename:
                raise AssertionError("No pinned baseline signature for " + skill)
            target = compat._MAP.get(skill) or corrections.get(skill)
            if not target:
                raise AssertionError("No candidate action for " + skill)
            grouped, action = target
            if grouped not in registry or (action and action not in registry[grouped]):
                raise AssertionError("Candidate action missing for " + skill)
            names = set(saved["params"])
        if synthetic_entity_id and {"instanceId", "path"}.issubset(names):
            names.add("entityId")
        result[skill] = names
    return result


# Producer:Betsy
