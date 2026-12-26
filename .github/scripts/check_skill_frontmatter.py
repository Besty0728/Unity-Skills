#!/usr/bin/env python3
"""SKILL.md Frontmatter Compliance Check (CI).

背景：Codex / Claude 等原生 skill 发现器把每个名为 SKILL.md 的文件当成一个独立
skill 注册，discovery 阶段读取 frontmatter `description` 做触发匹配。
`description` 超过 1024 字符会被直接拒绝加载（"Skipped loading N skill(s) due
to invalid SKILL.md files"）。v2.3.0 发布曾因超限 skill 被发现器拒载而翻车，
本脚本把其中可自动化的硬性部分落成 CI 门槛；/skillcheck 经 skill_inventory.py
调用它，不另写一套。

校验范围：
  - SkillsForUnity/unity-skills~/SKILL.md（随包顶层入口）
  - SkillsForUnity/unity-skills-eval~/SKILL.md（随包评测 Skill）
  - .claude/skills/*/SKILL.md 与 .agents/skills/*/SKILL.md（仓库维护者项目 Skill）
  - 各 Skill 目录下的 agents/openai.yaml（若存在）

校验规则（任一违规即失败）：
  1. description 长度 ≤ 1024 字符（按字符数，非字节数，含中文）；> 250 字符输出软告警（Claude Code `/skills` 截断提醒）
  2. name 长度 ≤ 64 字符且符合小写连字符正则 `^[a-z0-9]+(-[a-z0-9]+)*$`
  3. compatibility（若存在）长度 ≤ 500 字符；正文行数 ≤ 500 行
  4. YAML frontmatter 结构合法：以 `---` 开头并正确闭合；`name` 与 `description` 两个必填键存在且非空
  5. 文件开头无 UTF-8 BOM（EF BB BF）；agents/openai.yaml（若存在）须无 BOM 且为合法 YAML（字段 ≤ 1024）
  6. SkillsForUnity/unity-skills~/skills/ 下（任意深度）不得有名为 SKILL.md 的文件：
     模块入口应叫 MODULE.md，索引应叫 INDEX.md，否则发现器会把它注册成独立 skill

用法：
    python3 .github/scripts/check_skill_frontmatter.py [仓库根目录，默认当前目录]
"""
from __future__ import annotations

import glob
import json
import os
import re
import sys

try:
    import yaml
except ImportError:  # pragma: no cover
    print("[frontmatter-check] 需要 PyYAML（pip install pyyaml）", file=sys.stderr)
    raise

MAX_DESCRIPTION_CHARS = 1024
SOFT_DESCRIPTION_CHARS = 250
MAX_NAME_CHARS = 64
MAX_COMPATIBILITY_CHARS = 500
MAX_BODY_LINES = 500
MAX_OPENAI_YAML_VALUE_CHARS = 1024
NAME_PATTERN = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
BOM = b"\xef\xbb\xbf"
PACKAGE_DIR = os.path.join("SkillsForUnity", "unity-skills~")
EVAL_PACKAGE_DIR = os.path.join("SkillsForUnity", "unity-skills-eval~")
ROOT_DOC = "SKILL.md"
OPENAI_MANIFEST_REL = os.path.join("agents", "openai.yaml")
SKILLS_SH_CONFIG = "skills.sh.json"


def _is_internal_metadata(data: dict) -> bool:
    meta = data.get("metadata")
    if not isinstance(meta, dict):
        return False
    val = meta.get("internal")
    return val is True or val in ("true", "1")


def check_skills_sh_config(repo_root: str) -> tuple[bool, list[str]]:
    """校验根目录可选的 skills.sh.json，存在时验证其 paths 符合 Vercel skills CLI 规范。"""
    config_path = os.path.join(repo_root, SKILLS_SH_CONFIG)
    if not os.path.isfile(config_path):
        return False, []
    violations: list[str] = []
    with open(config_path, "rb") as f:
        raw = f.read()
    if raw.startswith(BOM):
        violations.append(f"{SKILLS_SH_CONFIG}: 文件开头含 UTF-8 BOM，应存为 UTF-8 无 BOM")
        raw = raw[len(BOM):]
    try:
        data = json.loads(raw.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        return True, violations + [f"{SKILLS_SH_CONFIG}: JSON 解析失败 — {exc}"]
    if not isinstance(data, dict) or not isinstance(data.get("paths"), list) or not data["paths"]:
        return True, violations + [f"{SKILLS_SH_CONFIG}: 缺少非空数组字段 `paths`"]
    for entry in data["paths"]:
        if not isinstance(entry, str) or not entry.startswith("./") or "\\" in entry:
            violations.append(f"{SKILLS_SH_CONFIG}: path `{entry}` 必须是以 `./` 开头的 POSIX 相对路径")
            continue
        target = os.path.normpath(os.path.join(repo_root, entry))
        if not os.path.isdir(target):
            violations.append(f"{SKILLS_SH_CONFIG}: path `{entry}` 指向的目录不存在")
    return True, violations


def find_misnamed_skill_docs(repo_root: str) -> list[str]:
    """skills/ 下任意深度的 SKILL.md；只有根 SKILL.md 允许存在。"""
    pattern = os.path.join(repo_root, PACKAGE_DIR, "skills", "**", ROOT_DOC)
    return sorted(glob.glob(pattern, recursive=True))


def find_project_skill_docs(repo_root: str) -> list[str]:
    paths = []
    for root in (os.path.join(".claude", "skills"), os.path.join(".agents", "skills")):
        paths.extend(glob.glob(os.path.join(repo_root, root, "*", ROOT_DOC)))
    return sorted(paths)


def parse_frontmatter(raw_bytes: bytes) -> tuple[bool, dict | None, str | None, int]:
    """返回 (结构合法, 解析出的 dict 或 None, 错误信息或 None, 正文行数)。"""
    text = raw_bytes.decode("utf-8", errors="replace")
    if not text.startswith("---"):
        return False, None, "文件未以 `---` 开头，frontmatter 缺失", 0

    # 跳过起始 `---` 行，找下一个独占一行的 `---` 作为闭合标记
    lines = text.split("\n")
    if lines[0].strip() != "---":
        return False, None, "首行不是独立的 `---`", 0

    closing_index = None
    for i in range(1, len(lines)):
        if lines[i].strip() == "---":
            closing_index = i
            break

    if closing_index is None:
        return False, None, "`---` frontmatter 未正确闭合", 0

    yaml_block = "\n".join(lines[1:closing_index])
    try:
        data = yaml.safe_load(yaml_block)
    except yaml.YAMLError as exc:
        return False, None, f"YAML 解析失败: {exc}", 0

    if not isinstance(data, dict):
        return False, None, "frontmatter 内容不是合法的 YAML 映射", 0

    body_lines = lines[closing_index + 1:]
    if body_lines and body_lines[-1] == "":
        body_lines = body_lines[:-1]
    return True, data, None, len(body_lines)


def _walk_yaml_strings(node: object, prefix: str = "") -> list[tuple[str, str]]:
    found: list[tuple[str, str]] = []
    if isinstance(node, dict):
        for k, v in node.items():
            key = f"{prefix}.{k}" if prefix else str(k)
            found.extend(_walk_yaml_strings(v, key))
    elif isinstance(node, list):
        for i, v in enumerate(node):
            found.extend(_walk_yaml_strings(v, f"{prefix}[{i}]"))
    elif isinstance(node, str):
        found.append((prefix, node))
    return found


def check_openai_manifest(skill_dir: str, repo_root: str) -> list[str]:
    """校验 Skill 目录下可选的 agents/openai.yaml。"""
    manifest_path = os.path.join(skill_dir, OPENAI_MANIFEST_REL)
    if not os.path.isfile(manifest_path):
        return []
    rel = os.path.relpath(manifest_path, repo_root).replace(os.sep, "/")
    violations: list[str] = []
    with open(manifest_path, "rb") as f:
        raw = f.read()
    if raw.startswith(BOM):
        violations.append(f"{rel}: 文件开头含 UTF-8 BOM，应存为 UTF-8 无 BOM")
        raw = raw[len(BOM):]
    try:
        data = yaml.safe_load(raw.decode("utf-8", errors="replace"))
    except yaml.YAMLError as exc:
        return violations + [f"{rel}: YAML 解析失败 — {exc}"]
    if not isinstance(data, dict):
        return violations + [f"{rel}: 内容不是合法的 YAML 映射"]
    for key, val in _walk_yaml_strings(data):
        if len(val) > MAX_OPENAI_YAML_VALUE_CHARS:
            violations.append(f"{rel}: 字段 `{key}` 长度 {len(val)} > {MAX_OPENAI_YAML_VALUE_CHARS}")
    return violations


def check_root_doc(
    path: str,
    rel_path: str,
    warnings: list[str] | None = None,
    *,
    require_internal: bool = False,
) -> tuple[list[str], int]:
    """返回 (违规列表, description 字符数)。"""
    violations: list[str] = []

    with open(path, "rb") as f:
        raw_bytes = f.read()

    if raw_bytes.startswith(BOM):
        violations.append(f"{rel_path}: 文件开头含 UTF-8 BOM（EF BB BF），应存为 UTF-8 无 BOM")
        raw_bytes = raw_bytes[len(BOM):]

    structurally_ok, data, err, body_line_count = parse_frontmatter(raw_bytes)
    if not structurally_ok:
        return violations + [f"{rel_path}: frontmatter 结构非法 — {err}"], 0

    name = data.get("name")
    description = data.get("description")
    compatibility = data.get("compatibility")

    if not name or not str(name).strip():
        violations.append(f"{rel_path}: frontmatter 缺少必填键 `name` 或为空")
    else:
        name_str = str(name).strip()
        if len(name_str) > MAX_NAME_CHARS:
            violations.append(f"{rel_path}: name 长度 {len(name_str)} 字符 > {MAX_NAME_CHARS}")
        elif not NAME_PATTERN.match(name_str):
            violations.append(
                f"{rel_path}: name `{name_str}` 不符合 Agent Skills 小写连字符规范 `^[a-z0-9]+(-[a-z0-9]+)*$`"
            )

    if compatibility is not None and len(str(compatibility)) > MAX_COMPATIBILITY_CHARS:
        violations.append(
            f"{rel_path}: compatibility 长度 {len(str(compatibility))} 字符 > {MAX_COMPATIBILITY_CHARS}"
        )

    if body_line_count > MAX_BODY_LINES:
        violations.append(f"{rel_path}: 正文行数 {body_line_count} > {MAX_BODY_LINES}")

    if require_internal and not _is_internal_metadata(data):
        violations.append(f"{rel_path}: 启用 skills.sh.json 分发时，内部/评测技能必须声明 `metadata.internal: true`")

    if not description or not str(description).strip():
        violations.append(f"{rel_path}: frontmatter 缺少必填键 `description` 或为空")
        return violations, 0

    desc_len = len(str(description))
    if desc_len > MAX_DESCRIPTION_CHARS:
        violations.append(
            f"{rel_path}: description 长度 {desc_len} 字符 > {MAX_DESCRIPTION_CHARS}"
            "，会被 Codex/Claude 发现器拒载"
        )
    elif desc_len > SOFT_DESCRIPTION_CHARS and warnings is not None:
        warnings.append(
            f"{rel_path}: description 长度 {desc_len} 字符 > {SOFT_DESCRIPTION_CHARS}（Claude Code `/skills` 列表将在 250 字符截断）"
        )
    return violations, desc_len


def main() -> int:
    repo_root = sys.argv[1] if len(sys.argv) > 1 else "."
    root_doc = os.path.join(repo_root, PACKAGE_DIR, ROOT_DOC)

    if not os.path.isfile(root_doc):
        print("[frontmatter-check] 未找到根 SKILL.md，检查扫描路径是否正确", file=sys.stderr)
        return 1

    warnings: list[str] = []
    has_skills_sh, skills_sh_violations = check_skills_sh_config(repo_root)
    rel_root = os.path.relpath(root_doc, repo_root).replace(os.sep, "/")
    violations, desc_len = check_root_doc(root_doc, rel_root, warnings)
    violations.extend(skills_sh_violations)
    violations.extend(check_openai_manifest(os.path.dirname(root_doc), repo_root))

    eval_doc = os.path.join(repo_root, EVAL_PACKAGE_DIR, ROOT_DOC)
    eval_checked = 0
    if os.path.isfile(eval_doc):
        eval_checked = 1
        rel_eval = os.path.relpath(eval_doc, repo_root).replace(os.sep, "/")
        eval_violations, _ = check_root_doc(eval_doc, rel_eval, warnings, require_internal=has_skills_sh)
        violations.extend(eval_violations)
        violations.extend(check_openai_manifest(os.path.dirname(eval_doc), repo_root))

    project_docs = find_project_skill_docs(repo_root)
    for path in project_docs:
        rel_path = os.path.relpath(path, repo_root).replace(os.sep, "/")
        doc_violations, _ = check_root_doc(path, rel_path, warnings, require_internal=has_skills_sh)
        violations.extend(doc_violations)
        violations.extend(check_openai_manifest(os.path.dirname(path), repo_root))
    for path in find_misnamed_skill_docs(repo_root):
        rel_path = os.path.relpath(path, repo_root).replace(os.sep, "/")
        violations.append(
            f"{rel_path}: skills/ 下不得有 SKILL.md（发现器会注册为独立 skill）；"
            "模块入口改名 MODULE.md，索引改名 INDEX.md"
        )

    print("🔍 SKILL.md Frontmatter Compliance Check (CI)")
    print("━" * 30)
    print(f"根文档：{rel_root}")
    print(f"description: {desc_len} 字符（硬上限 {MAX_DESCRIPTION_CHARS}，建议 ≤ {SOFT_DESCRIPTION_CHARS}）")
    print(f"评测 Skill 文档：{eval_checked}，项目 Skill 文档：{len(project_docs)}")
    for w in warnings:
        print(f"  [WARN] {w}")

    if violations:
        print(f"\n🔴 发现 {len(violations)} 项违规")
        for v in violations:
            print(f"  - {v}")
        print("\n" + "━" * 30)
        print(f"❌ 未通过：{len(violations)} 项违规")
        return 1

    print("\n" + "━" * 30)
    print("✅ 通过：0 项超限，0 BOM，frontmatter 与 openai.yaml 全部合法，skills/ 下无误名 SKILL.md")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

# Producer:Betsy
