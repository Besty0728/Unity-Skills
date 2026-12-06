"""Declaration checks for offline models, including the frozen 3.0.4 baseline.

Retired APIs are checked against a snapshot from the actual baseline, while still-present
APIs use current C# declarations. A retired API must also have a candidate bridge whose
corresponding grouped skill and action exist in the current source. This offline model does
not replace live candidate or baseline tests.
"""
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


def declarations(surface, synthetic_entity_id=False):
    root = os.path.join(REPO, "SkillsForUnity", "Editor", "Skills")
    with open(os.path.join(os.path.dirname(__file__), "legacy_surface_3_0_4.json"), encoding="utf-8") as stream:
        baseline = json.load(stream)["skills"]
    result = {}
    for skill, filename in surface.items():
        with open(os.path.join(root, filename), encoding="utf-8-sig") as stream:
            source = stream.read()
        marker = '[UnitySkill("' + skill + '"'
        if marker in source:
            names = _parameters(source, source.index(marker), skill)
        else:
            saved = baseline.get(skill)
            target = compat._MAP.get(skill)
            if not saved or saved["file"] != filename or not target:
                raise AssertionError("No pinned baseline or compatibility mapping: " + skill)
            grouped, action = target
            if '[UnitySkill("' + grouped + '"' not in source or (
                    action and '[SkillAction("' + action + '"' not in source):
                raise AssertionError("Candidate action missing for " + skill)
            names = set(saved["params"])
        if synthetic_entity_id and {"instanceId", "path"}.issubset(names):
            names.add("entityId")
        result[skill] = names
    return result


# Producer:Betsy
