"""Headless Claude Code, Codex, and Antigravity (`agy`) subject runs with neutral frozen docs.

The subject gets a fresh empty cwd and a copy of the frozen installed docs, both at neutral
random /tmp paths outside the repo and the Unity project, so neither labels nor eval files are
reachable through its working directory. The whole process group is killed on timeout so no
curl/python child keeps writing to Unity after the attempt ends.
"""
import hashlib
import json
import os
import re
import secrets
import shutil
import signal
import subprocess
import tempfile
import time

SANDBOX_ROOT = "/tmp/eve-s"
DOCS_ROOT = "/tmp/eve-d"
FLAGS = [
    "--output-format", "stream-json", "--verbose",
    "--safe-mode",
    "--strict-mcp-config",
    "--disable-slash-commands",
    "--setting-sources", "project",
    "--dangerously-skip-permissions",
    "--no-session-persistence",
    "--tools", "Bash,Read,Write,Edit",
]
WARM_PREFACE = ("You have already read this project's Unity Editor automation protocol earlier in "
                "this session. Its full text follows; treat it as known context.\n\n")


# Session-linked variables of controlling agent sessions, and tuning knobs that would make
# a subject's reasoning/output budget depend on whoever launched the harness instead of --effort.
DROP_ENV = {
    "CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SSE_PORT", "CLAUDE_CODE_CHILD_SESSION",
    "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_MESSAGING_SOCKET", "CLAUDE_CODE_MESSAGING_TOKEN",
    "CLAUDE_CODE_SESSION_ATTENDED", "CLAUDE_CODE_EXECPATH", "CLAUDE_PID", "CLAUDE_PLUGIN_DATA",
    "CLAUDE_EFFORT", "MAX_THINKING_TOKENS", "CLAUDE_CODE_MAX_OUTPUT_TOKENS", "CLAUDE_AUTOCOMPACT_PCT_OVERRIDE",
    "CLAUDE_CODE_FILE_READ_MAX_OUTPUT_TOKENS", "ENABLE_TOOL_SEARCH", "CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS",
    "CLAUDE_CODE_NO_FLICKER", "CLAUDE_CODE_SCROLL_SPEED", "CLAUDE_CODE_SKIP_FAST_MODE_NETWORK_ERRORS",
    "AGY_BROWSER_ACTIVE_PORT_FILE", "AGY_PRISM_PLUGIN_DATA", "AGY_REQUIRE_AUTHENTICATED_UI_BOOTSTRAP",
    "AGY_ACCOUNT", "AGY_CLI_OSC94",
    "ANTIGRAVITY_AGENT", "ANTIGRAVITY_AGENTAPI_EXE", "ANTIGRAVITY_APP_DATA_DIR",
    "ANTIGRAVITY_CONVERSATION_ID", "ANTIGRAVITY_CSRF_TOKEN", "ANTIGRAVITY_LS_ADDRESS",
    "ANTIGRAVITY_LS_VERSION", "ANTIGRAVITY_PROJECT_ID", "ANTIGRAVITY_SOURCE_METADATA",
    "ANTIGRAVITY_TRAJECTORY_ID",
    "BASH_ENV", "ENV", "ZDOTDIR",
}
SECRET_HINTS = ("TOKEN", "KEY", "SECRET", "PASSWORD")
RECORD_PREFIXES = ("CLAUDE", "ANTHROPIC", "ENABLE_", "MAX_THINKING", "DISABLE_", "BASH_DEFAULT")
AGY_RECORD_PREFIXES = ("AGY_", "ANTIGRAVITY_", "GEMINI_", "GOOGLE_")
AGY_ALLOWED_ENV = {"AGY_ADC_AUTH"}
AGY_MAX_RULE_BYTES = 24000
AGY_CONFLICTING_SKILL_RE = re.compile(r"unity[-_]?skills|unity[-_]?eval|usk[-_]?eval", re.IGNORECASE)
AGY_FRONTMATTER_NAME_RE = re.compile(r"^\s*name\s*:\s*['\"]?([^'\"\r\n#]+?)['\"]?\s*$", re.MULTILINE)
CODEX_DISABLE = ("plugins", "apps", "hooks", "memories", "multi_agent", "multi_agent_v2",
                 "browser_use", "browser_use_external", "computer_use", "image_generation",
                 "workspace_dependencies", "skill_search", "skill_mcp_dependency_install")
CLAUDE_AUTH_ENV = ("ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_API_KEY", "ANTHROPIC_BASE_URL")


def agy_binary(environ=None):
    """Resolve the `agy` CLI executable from PATH, falling back to ~/.local/bin/agy."""
    path = (os.environ if environ is None else environ).get("PATH")
    found = shutil.which("agy", path=path)
    if found:
        return found
    fallback = os.path.expanduser("~/.local/bin/agy")
    return fallback if os.path.isfile(fallback) and os.access(fallback, os.X_OK) else "agy"


def child_env(host="claude"):
    env = {}
    for k, v in os.environ.items():
        if k in DROP_ENV or k.startswith("ANTIGRAVITY_"):
            continue
        if host == "codex" and k.startswith(("CODEX_", "CLAUDE_")):
            continue
        if host == "agy":
            if k.startswith(("CODEX_", "CLAUDE_")):
                continue
            if k.startswith("AGY_") and k not in AGY_ALLOWED_ENV:
                continue
        env[k] = v
    if host == "claude":
        source = os.environ.get("CLAUDE_CONFIG_DIR", os.path.expanduser("~/.claude"))
        try:
            with open(os.path.join(source, "settings.json"), "r", encoding="utf-8-sig") as handle:
                settings = json.load(handle)
            configured = settings.get("env") or {}
            if isinstance(configured, dict):
                for key in CLAUDE_AUTH_ENV:
                    if key not in env and isinstance(configured.get(key), str):
                        env[key] = configured[key]
        except (OSError, ValueError, AttributeError):
            pass
    return env


def env_record(host="claude"):
    """Names (and non-secret values) of the host-relevant variables the subject inherits."""
    out = {}
    extra = ("OPENAI",) if host == "codex" else (AGY_RECORD_PREFIXES if host == "agy" else ())
    prefixes = RECORD_PREFIXES + extra
    for key, value in sorted(child_env(host).items()):
        if key.startswith(prefixes):
            out[key] = "<set>" if any(h in key for h in SECRET_HINTS) else value
    return out


def neutral_dirs(frozen_docs):
    token = secrets.token_hex(6)
    sandbox = os.path.join(SANDBOX_ROOT, token)
    docs_parent = os.path.join(DOCS_ROOT, secrets.token_hex(6))
    docs = os.path.join(docs_parent, "docs")
    os.makedirs(sandbox)
    try:
        shutil.copytree(frozen_docs, docs)
    except OSError:
        shutil.rmtree(sandbox, ignore_errors=True)
        shutil.rmtree(docs_parent, ignore_errors=True)
        raise
    return sandbox, docs, docs_parent


def build_command(prompt, model, effort, docs, budget_usd, warm, host="claude"):
    if host == "codex":
        cmd = ["codex", "exec", "--json", "--ephemeral", "--skip-git-repo-check",
               "--ignore-user-config", "--ignore-rules", "--color", "never",
               "--dangerously-bypass-approvals-and-sandbox", "--add-dir", docs,
               "--model", model, "-c", "model_reasoning_effort=" + json.dumps(effort),
               "-c", "project_doc_max_bytes=0", "-c", 'web_search="disabled"',
               "-c", "features.skip_host_skill_discovery=true"]
        for feature in CODEX_DISABLE:
            cmd += ["--disable", feature]
        if warm:
            with open(os.path.join(docs, "SKILL.md"), "r", encoding="utf-8-sig") as handle:
                cmd += ["-c", "developer_instructions=" + json.dumps(WARM_PREFACE + handle.read())]
        return cmd + [prompt]
    if host == "agy":
        # Note: `agy -p` consumes its immediately following argument as the prompt, so `-p <prompt>`
        # stays at the tail and isolation `--settings` is spliced before it by `_agy_isolation`.
        # When `warm=True`, `_agy_isolation` writes `WARM_PREFACE + frozen SKILL.md` into sandbox
        # `AGENTS.md` (auto-loaded as an always-on workspace rule, <= 24,000 bytes).
        cmd = ["agy", "--output-format", "stream-json", "--disable-slash-commands",
               "--dangerously-skip-permissions", "--add-dir", docs, "--model", model]
        if effort and effort != "default":
            cmd += ["--effort", effort]
        return cmd + ["-p", prompt]
    if host != "claude":
        raise ValueError("unknown subject host: %s" % host)
    cmd = ["claude", "-p", prompt, "--model", model, "--effort", effort] + FLAGS + \
          ["--max-budget-usd", "%.2f" % budget_usd, "--add-dir", docs]
    if warm:
        with open(os.path.join(docs, "SKILL.md"), "r", encoding="utf-8") as handle:
            cmd += ["--append-system-prompt", WARM_PREFACE + handle.read()]
    return cmd


def redact(cmd, prompt):
    out, skip = [], False
    for token in cmd:
        if skip:
            out.append("<SKILL.md contents>")
            skip = False
        elif token == "--append-system-prompt":
            out.append(token)
            skip = True
        elif token.startswith("developer_instructions="):
            out.append("developer_instructions=<SKILL.md contents>")
        elif token.startswith("model_providers."):
            out.append(token.split("=", 1)[0] + "=<transport configuration>")
        else:
            out.append("<prompt>" if token == prompt else token)
    return out


def run(prompt_template, model, effort, frozen_docs, out_dir, timeout_s, budget_usd, warm=True,
        host="claude"):
    """Run one subject; prompt_template may contain {docs} for the neutral docs path."""
    os.makedirs(out_dir, exist_ok=True)
    sandbox, docs, docs_parent = neutral_dirs(frozen_docs)
    prompt = prompt_template.replace("{docs}", docs)
    cmd = []
    stream_path = os.path.join(out_dir, "subject.stream.jsonl")
    stderr_path = os.path.join(out_dir, "subject.stderr.txt")
    with open(os.path.join(out_dir, "subject.prompt.txt"), "w", encoding="utf-8") as handle:
        handle.write(prompt)
    started = time.time()
    timed_out = False
    codex_home = None
    identity_proxy = None
    agy_harness_files = []
    launch_error = None
    finalization_errors = []
    isolation_verified = False if host in ("codex", "agy") else None
    returncode = None
    process_cleanup = {"attempted": False, "ok": True, "errors": []}
    launch_env = child_env(host)
    try:
        cmd = build_command(prompt, model, effort, docs, budget_usd, warm, host=host)
        if host == "codex":
            codex_home, transport, identity_proxy = _codex_home(timeout_s=timeout_s)
            launch_env["CODEX_HOME"] = codex_home
            isolation = _codex_isolation(cmd, sandbox, launch_env, out_dir)
            isolation_verified = True
            # Transport and isolation overrides must precede the positional prompt.
            cmd = cmd[:-1] + isolation + transport + cmd[-1:]
        elif host == "agy":
            isolation, agy_harness_files = _agy_isolation(sandbox, docs, warm, launch_env, out_dir)
            isolation_verified = True
            # Splice --settings right before `-p <prompt>` and resolve binary if not on PATH.
            cmd = cmd[:-2] + isolation + cmd[-2:]
            if cmd and cmd[0] == "agy":
                cmd[0] = agy_binary(launch_env)
        with open(stream_path, "w", encoding="utf-8") as out, open(stderr_path, "w", encoding="utf-8") as err:
            proc = subprocess.Popen(cmd, cwd=sandbox, stdin=subprocess.DEVNULL, stdout=out, stderr=err, env=launch_env,
                                    start_new_session=True)
            try:
                returncode = proc.wait(timeout=timeout_s)
            except subprocess.TimeoutExpired:
                timed_out = True
                process_cleanup = _kill_group(proc)
                # _kill_group performs bounded waits and captures the leader's final status.
                # Never wait again without a deadline when group cleanup is uncertain.
                returncode = process_cleanup.get("leaderReturnCode")
                if returncode is None:
                    returncode = proc.poll()
    except (OSError, ValueError) as exc:
        launch_error = "%s: %s" % (type(exc).__name__, exc)
        with open(stderr_path, "a", encoding="utf-8") as err:
            err.write(launch_error + "\n")
        open(stream_path, "a", encoding="utf-8").close()
    finally:
        wall = time.time() - started
        outputs = []

        def finalize(label, action):
            # Preserve cleanup certainty even if collection or proxy shutdown fails.
            try:
                return action()
            except Exception as exc:
                finalization_errors.append("%s: %s: %s" % (label, type(exc).__name__, exc))
                return None

        if agy_harness_files:
            finalize("cleanup_agy_sandbox", lambda: _cleanup_agy_sandbox(sandbox, agy_harness_files))
        outputs = finalize("collect_outputs", lambda: _collect_outputs(
            sandbox, os.path.join(out_dir, "subject_outputs"))) or []
        finalize("remove_sandbox", lambda: shutil.rmtree(sandbox, ignore_errors=True))
        finalize("remove_docs", lambda: shutil.rmtree(docs_parent, ignore_errors=True))
        if identity_proxy:
            finalize("close_identity_proxy", identity_proxy.close)

            def write_identity():
                with open(os.path.join(out_dir, "subject.identity.json"), "w", encoding="utf-8") as handle:
                    json.dump(identity_proxy.metadata(), handle, indent=2)

            finalize("write_identity", write_identity)
        if codex_home:
            finalize("remove_codex_home", lambda: shutil.rmtree(codex_home, ignore_errors=True))
    answer, answer_error = _read_answer(os.path.join(out_dir, "subject_outputs", "final.json"))
    finalization_errors.extend("collect_outputs %s: %s" % (item["path"], item["error"])
                               for item in outputs if "error" in item)
    if finalization_errors:
        launch_error = "; ".join(([launch_error] if launch_error else []) + finalization_errors)
    return {"returncode": returncode, "timedOut": timed_out, "wallSeconds": round(wall, 2),
            "stream": stream_path, "stderr": stderr_path, "command": redact(cmd, prompt),
            "host": host, "model": model, "effort": effort, "warm": warm,
            "budgetUsd": budget_usd if host == "claude" else None,
            "budgetSupported": host == "claude", "requestedBudgetUsd": budget_usd,
            "hostError": launch_error, "processCleanup": process_cleanup,
            "finalizationErrors": finalization_errors,
            "identity": os.path.join(out_dir, "subject.identity.json") if host == "codex" else None,
            "isolation": os.path.join(out_dir, "subject.isolation.json") if host in ("codex", "agy") else None,
            "isolationVerified": isolation_verified,
            "timeoutSeconds": timeout_s, "outputs": outputs, "answer": answer, "answerError": answer_error,
            "env": env_record(host),
            "startedAt": started}


def _prompt_strings(value):
    if isinstance(value, str):
        yield value
    elif isinstance(value, dict):
        for item in value.values():
            yield from _prompt_strings(item)
    elif isinstance(value, list):
        for item in value:
            yield from _prompt_strings(item)


def _skill_inventory(prompt):
    text = "\n".join(_prompt_strings(prompt))
    roots = dict(re.findall(r"^- `(r\d+)` = `([^`]+)`$", text, re.MULTILINE))
    entries = re.findall(r"\(file: (r\d+)/([^\n)]+)\)", text)
    paths = []
    for alias, relative in entries:
        if alias not in roots:
            raise ValueError("Codex skill catalog contains unresolved root: " + alias)
        paths.append(os.path.join(roots[alias], relative))
    if "### Skill roots" in text and not roots:
        raise ValueError("Codex skill catalog roots could not be parsed")
    return roots, paths


def _codex_isolation(cmd, sandbox, launch_env, out_dir):
    """Disable each discovered host skill and verify a local, model-free prompt render.

    debug prompt-input lacks exec's --ignore-user-config. Its equivalent here is the fresh
    CODEX_HOME with no config.toml; both invocations use identical -c and feature overrides.
    Transport overrides are added after this check and cannot affect skill discovery.
    """
    home = launch_env["CODEX_HOME"]
    if os.path.exists(os.path.join(home, "config.toml")):
        raise ValueError("Codex isolation requires an empty user config")
    debug = [cmd[0], "debug", "prompt-input"]
    index = 2
    while index < len(cmd) - 1:
        option = cmd[index]
        if option in ("-c", "--enable", "--disable"):
            debug.extend(cmd[index:index + 2])
            index += 2
        elif option == "--model":
            debug.extend(["-c", "model=" + json.dumps(cmd[index + 1])])
            index += 2
        elif option in ("--color", "--add-dir"):
            index += 2
        else:
            index += 1
    allowed = os.path.realpath(os.path.join(home, "skills", ".system"))

    def is_external(path):
        resolved = os.path.realpath(path)
        return resolved != allowed and not resolved.startswith(allowed + os.sep)

    def render(extra):
        try:
            result = subprocess.run(debug + extra + ["isolation preflight"], cwd=sandbox,
                                    env=launch_env, stdin=subprocess.DEVNULL, capture_output=True,
                                    text=True, timeout=20, check=False)
        except subprocess.TimeoutExpired as exc:
            raise ValueError("Codex isolation prompt render timed out") from exc
        if result.returncode:
            raise ValueError("Codex isolation prompt render failed (rc=%s)" % result.returncode)
        try:
            prompt = json.loads(result.stdout)
        except ValueError as exc:
            raise ValueError("Codex isolation prompt render returned invalid JSON") from exc
        if not isinstance(prompt, list) or not prompt:
            raise ValueError("Codex isolation prompt render returned no prompt messages")
        return _skill_inventory(prompt)

    evidence = {"verified": False, "mechanism": "explicit skill file disables + offline prompt render",
                "allowedSystemRoot": allowed, "disabledPaths": [], "initialRoots": {}, "verifiedRoots": {}}
    try:
        roots, paths = render([])
        evidence["initialRoots"] = roots
        disabled = sorted({path for path in paths if is_external(path)} |
                          {os.path.realpath(path) for path in paths if is_external(path)})
        evidence["disabledPaths"] = disabled
        config = "skills.config=" + _toml_value([{"path": path, "enabled": False} for path in disabled])
        override = ["-c", config]
        verified, _ = render(override)
        if not verified:
            raise ValueError("Codex isolation render has no verifiable skill roots")
        evidence["verifiedRoots"] = verified
        external = [root for root in verified.values() if is_external(root)]
        if external:
            raise ValueError("Codex isolation failed: external skill roots remain: " + ", ".join(external))
        evidence["verified"] = True
        return override
    except (OSError, ValueError) as exc:
        evidence["error"] = "%s: %s" % (type(exc).__name__, exc)
        raise
    finally:
        with open(os.path.join(out_dir, "subject.isolation.json"), "w", encoding="utf-8") as handle:
            json.dump(evidence, handle, indent=2)


def _toml_value(value):
    if isinstance(value, str):
        return json.dumps(value, ensure_ascii=False)
    if isinstance(value, bool):
        return str(value).lower()
    if isinstance(value, (int, float)):
        return str(value)
    if isinstance(value, list):
        return "[" + ",".join(_toml_value(v) for v in value) + "]"
    if isinstance(value, dict):
        return "{" + ",".join(json.dumps(k) + "=" + _toml_value(v) for k, v in value.items()) + "}"
    raise ValueError("unsupported Codex transport setting")


def _codex_home(timeout_s=60):
    """Copy authentication only; carry the selected API transport, never host instructions/settings."""
    import tomllib
    from .codex_proxy import CodexProxy
    source = os.environ.get("CODEX_HOME", os.path.expanduser("~/.codex"))
    provider, entry = "openai", {"name": "OpenAI", "requires_openai_auth": True, "wire_api": "responses"}
    config_path = os.path.join(source, "config.toml")
    if os.path.isfile(config_path):
        with open(config_path, "rb") as handle:
            config = tomllib.load(handle)
        provider = config.get("model_provider") or "openai"
        entry = dict((config.get("model_providers") or {}).get(provider) or entry)
    auth = os.path.join(source, "auth.json")
    if not entry.get("base_url"):
        auth_record = {}
        if os.path.isfile(auth):
            with open(auth, "r", encoding="utf-8") as handle:
                auth_record = json.load(handle)
        chatgpt = auth_record.get("auth_mode") == "chatgpt" or bool(auth_record.get("tokens"))
        entry["base_url"] = os.environ.get("OPENAI_BASE_URL") or (
            "https://chatgpt.com/backend-api/codex" if chatgpt else "https://api.openai.com/v1")
    if not re.fullmatch(r"[A-Za-z0-9_-]+", provider):
        raise ValueError("unsupported Codex provider name")
    target = tempfile.mkdtemp(prefix="eve-c-", dir="/tmp")
    proxy = None
    try:
        if os.path.isfile(auth):
            shutil.copy2(auth, os.path.join(target, "auth.json"))
            os.chmod(os.path.join(target, "auth.json"), 0o600)
        proxy = CodexProxy(entry["base_url"], timeout_s=timeout_s)
        entry["base_url"] = proxy.base_url
        entry["supports_websockets"] = False
        transport = ["-c", "model_provider=" + _toml_value(provider),
                     "-c", "model_providers." + provider + "=" + _toml_value(entry)]
        return target, transport, proxy
    except (OSError, ValueError):
        shutil.rmtree(target, ignore_errors=True)
        if proxy:
            proxy.close()
        raise


def _agy_frontmatter_name(skill_dir):
    """Extract YAML frontmatter `name` from a skill directory's SKILL.md if present."""
    skill_file = os.path.join(skill_dir, "SKILL.md")
    try:
        with open(skill_file, "r", encoding="utf-8-sig", errors="replace") as handle:
            head = handle.read(2048)
    except OSError:
        return None
    if not head.startswith("---"):
        return None
    parts = head.split("---", 2)
    if len(parts) < 3:
        return None
    match = AGY_FRONTMATTER_NAME_RE.search(parts[1])
    return match.group(1).strip() if match else None


def _agy_manifest_entry_dirs(manifest_path, base_dir):
    """Return existing directories referenced in a personal skills.json/plugins.json manifest."""
    if not os.path.isfile(manifest_path):
        return []
    try:
        with open(manifest_path, "r", encoding="utf-8-sig") as handle:
            data = json.load(handle)
    except (OSError, ValueError):
        return []
    if not isinstance(data, dict):
        return []
    out = []
    for entry in data.get("entries") or []:
        if not isinstance(entry, dict) or not isinstance(entry.get("path"), str):
            continue
        raw = entry["path"]
        resolved = raw if os.path.isabs(raw) else os.path.join(base_dir, raw)
        if os.path.isdir(resolved):
            out.append(resolved)
    return out


def _agy_list_entries(directory):
    if not os.path.isdir(directory):
        return []
    try:
        return sorted(name for name in os.listdir(directory) if not name.startswith("."))
    except OSError:
        return []


def _agy_plugin_inventory(launch_env):
    """Query `agy plugin list --json` for all installed plugins (including non-standard paths)."""
    binary = agy_binary(launch_env)
    try:
        result = subprocess.run([binary, "plugin", "list", "--json"], env=launch_env,
                                stdin=subprocess.DEVNULL, capture_output=True, text=True,
                                timeout=20, check=False)
    except subprocess.TimeoutExpired as exc:
        raise ValueError("Agy isolation plugin inventory timed out") from exc
    if result.returncode:
        raise ValueError("Agy isolation plugin inventory failed (rc=%s): %s" % (
            result.returncode, (result.stderr or result.stdout).strip()[:200]))
    try:
        data = json.loads(result.stdout or "[]")
    except ValueError as exc:
        raise ValueError("Agy isolation plugin inventory returned invalid JSON") from exc
    if not isinstance(data, list):
        raise ValueError("Agy isolation plugin inventory must be a JSON list")
    return data


def _agy_isolation(sandbox, docs, warm, launch_env, out_dir, home_dir=None):
    """Isolate an `agy -p` run inside `sandbox` without mutating user files under `~/.gemini/`.

    Uses four layers:
    1. Workspace `.agents/{skills,plugins,rules,agents}.json` `exclude` manifests hiding every
       discovered global skill (`~/.gemini/config/skills`, `~/.gemini/antigravity/skills`,
       `~/.agents/skills`), global plugin (`~/.gemini/config/plugins` + `agy plugin list --json`),
       global rule (`~/.gemini/config/rules`), and global custom agent (`~/.gemini/config/agents`).
    2. Session-only `--settings` JSON with `disableSlashCommands`, `permissions.deny` blocking
       `mcp(*)` and `read_file(...)` on every global skill/plugin/rule/agent/claude/codex path.
    3. Fail-closed preflight rejecting un-excludable host leakage: Unity/eval skills inside
       CLI-priority `~/.gemini/antigravity-cli/skills` or `~/.gemini/skills`, non-empty global
       `~/.gemini/AGENTS.md` or `~/.gemini/GEMINI.md`, or enabled servers in
       `~/.gemini/config/mcp_config.json`.
    4. When `warm=True`, writes `WARM_PREFACE + frozen SKILL.md` into `sandbox/AGENTS.md`
       (verified <= 24,000 bytes so `agy` never truncates it).

    Always writes `out_dir/subject.isolation.json` as verifiable audit evidence.
    """
    home = os.path.abspath(home_dir or launch_env.get("HOME") or os.path.expanduser("~"))
    gemini_config = os.path.join(home, ".gemini", "config")
    evidence = {
        "verified": False,
        "mechanism": "workspace .agents exclude manifests + session --settings permissions.deny + unexcludable surface preflight",
        "home": home,
        "excludedSkills": [],
        "excludedPlugins": [],
        "excludedRules": [],
        "excludedAgents": [],
        "unexcludableCliSkills": [],
        "conflictingCliSkills": [],
        "globalRuleFiles": [],
        "globalMcpServers": [],
        "deniedPermissions": [],
        "manifestsWritten": [],
        "warmInjected": False,
        "warmFile": None,
        "warmBytes": 0,
        "warmSha256": None,
    }
    harness_files = []
    try:
        # 1. Discover excludable global skills.
        skill_dirs = [
            os.path.join(gemini_config, "skills"),
            os.path.join(home, ".gemini", "antigravity", "skills"),
            os.path.join(home, ".agents", "skills"),
        ] + _agy_manifest_entry_dirs(os.path.join(gemini_config, "skills.json"), gemini_config)
        excluded_skills = set()
        for sdir in skill_dirs:
            for entry in _agy_list_entries(sdir):
                excluded_skills.add(entry)
                fm_name = _agy_frontmatter_name(os.path.join(sdir, entry))
                if fm_name:
                    excluded_skills.add(fm_name)
        evidence["excludedSkills"] = sorted(excluded_skills)

        # 2. Discover excludable global plugins (directory scan + live `agy plugin list --json`).
        plugin_dirs = [os.path.join(gemini_config, "plugins")] + _agy_manifest_entry_dirs(
            os.path.join(gemini_config, "plugins.json"), gemini_config)
        excluded_plugins = set()
        for pdir in plugin_dirs:
            excluded_plugins.update(_agy_list_entries(pdir))
        for item in _agy_plugin_inventory(launch_env):
            if not isinstance(item, dict):
                continue
            if isinstance(item.get("name"), str) and item["name"].strip():
                excluded_plugins.add(item["name"].strip())
            if isinstance(item.get("path"), str) and item["path"].strip():
                excluded_plugins.add(os.path.basename(item["path"].rstrip("/\\")))
        evidence["excludedPlugins"] = sorted(excluded_plugins)

        # 3. Discover excludable global rules and custom agents.
        excluded_rules = set()
        for entry in _agy_list_entries(os.path.join(gemini_config, "rules")):
            excluded_rules.add(entry)
            if entry.endswith(".md"):
                excluded_rules.add(entry[:-3])
        evidence["excludedRules"] = sorted(excluded_rules)

        excluded_agents = set()
        for entry in _agy_list_entries(os.path.join(gemini_config, "agents")):
            excluded_agents.add(entry)
            if entry.endswith(".md"):
                excluded_agents.add(entry[:-3])
        evidence["excludedAgents"] = sorted(excluded_agents)

        # 4. Fail-closed check on un-excludable CLI-priority skill directories.
        unexcludable_dirs = (
            os.path.join(home, ".gemini", "antigravity-cli", "skills"),
            os.path.join(home, ".gemini", "skills"),
        )
        for udir in unexcludable_dirs:
            for entry in _agy_list_entries(udir):
                full_path = os.path.join(udir, entry)
                real_path = os.path.realpath(full_path)
                fm_name = _agy_frontmatter_name(full_path)
                rec = {"name": entry, "path": full_path, "realpath": real_path}
                if fm_name:
                    rec["frontmatterName"] = fm_name
                evidence["unexcludableCliSkills"].append(rec)
                probe = " ".join(s for s in (entry, os.path.basename(real_path), fm_name or "") if s)
                if AGY_CONFLICTING_SKILL_RE.search(probe):
                    evidence["conflictingCliSkills"].append(rec)
        if evidence["conflictingCliSkills"]:
            names = ", ".join(item["path"] for item in evidence["conflictingCliSkills"])
            raise ValueError("Agy isolation failed: un-excludable CLI skill conflicts with UnitySkills evaluation: " + names)

        # 5. Fail-closed check on personal root rules (~/.gemini/AGENTS.md, ~/.gemini/GEMINI.md).
        for name in ("AGENTS.md", "GEMINI.md"):
            rule_path = os.path.join(home, ".gemini", name)
            if os.path.isfile(rule_path):
                with open(rule_path, "r", encoding="utf-8-sig", errors="replace") as handle:
                    if handle.read().strip():
                        evidence["globalRuleFiles"].append(rule_path)
        if evidence["globalRuleFiles"]:
            raise ValueError("Agy isolation failed: personal global rule file cannot be excluded: " +
                             ", ".join(evidence["globalRuleFiles"]))

        # 6. Fail-closed check on enabled global MCP servers in ~/.gemini/config/mcp_config.json.
        mcp_path = os.path.join(gemini_config, "mcp_config.json")
        if os.path.isfile(mcp_path):
            with open(mcp_path, "r", encoding="utf-8-sig") as handle:
                raw_mcp = handle.read().strip()
            if raw_mcp:
                try:
                    mcp_data = json.loads(raw_mcp)
                except ValueError as exc:
                    raise ValueError("Agy isolation failed: unreadable global mcp_config.json") from exc
                servers = (mcp_data.get("mcpServers") or {}) if isinstance(mcp_data, dict) else {}
                if isinstance(servers, dict):
                    for sname, cfg in sorted(servers.items()):
                        if not (isinstance(cfg, dict) and cfg.get("disabled") is True):
                            evidence["globalMcpServers"].append(sname)
        if evidence["globalMcpServers"]:
            raise ValueError("Agy isolation failed: enabled global MCP servers in mcp_config.json: " +
                             ", ".join(evidence["globalMcpServers"]))

        # 7. Write workspace `.agents/` exclude manifests into sandbox.
        agents_dir = os.path.join(sandbox, ".agents")
        os.makedirs(agents_dir, exist_ok=True)
        manifests = (
            ("skills.json", evidence["excludedSkills"]),
            ("plugins.json", evidence["excludedPlugins"]),
            ("rules.json", evidence["excludedRules"]),
            ("agents.json", evidence["excludedAgents"]),
        )
        for filename, excludes in manifests:
            mpath = os.path.join(agents_dir, filename)
            with open(mpath, "w", encoding="utf-8") as handle:
                json.dump({"exclude": excludes}, handle, indent=2)
            harness_files.append(mpath)
            evidence["manifestsWritten"].append(os.path.join(".agents", filename))

        # 8. Handle warm=True / warm=False protocol context cleanly via sandbox AGENTS.md.
        for rule_name in ("AGENTS.md", "GEMINI.md"):
            existing = os.path.join(sandbox, rule_name)
            if os.path.exists(existing):
                raise ValueError("Agy isolation requires a clean sandbox without pre-existing " + rule_name)
        if warm:
            skill_path = os.path.join(docs, "SKILL.md")
            with open(skill_path, "r", encoding="utf-8-sig") as handle:
                warm_text = WARM_PREFACE + handle.read()
            encoded = warm_text.encode("utf-8")
            if len(encoded) > AGY_MAX_RULE_BYTES:
                raise ValueError("Agy warm context exceeds %d-byte rule limit (%d bytes)" % (
                    AGY_MAX_RULE_BYTES, len(encoded)))
            warm_path = os.path.join(sandbox, "AGENTS.md")
            with open(warm_path, "wb") as handle:
                handle.write(encoded)
            harness_files.append(warm_path)
            evidence["warmInjected"] = True
            evidence["warmFile"] = "AGENTS.md"
            evidence["warmBytes"] = len(encoded)
            evidence["warmSha256"] = hashlib.sha256(encoded).hexdigest()

        # 9. Build session-only --settings JSON with hard deny rules on MCP + global customization paths.
        deny_paths = [
            os.path.join(gemini_config, "skills"),
            os.path.join(home, ".gemini", "antigravity", "skills"),
            os.path.join(home, ".gemini", "antigravity-cli", "skills"),
            os.path.join(home, ".gemini", "skills"),
            os.path.join(gemini_config, "plugins"),
            os.path.join(gemini_config, "rules"),
            os.path.join(gemini_config, "agents"),
            os.path.join(home, ".gemini", "AGENTS.md"),
            os.path.join(home, ".gemini", "GEMINI.md"),
            os.path.join(home, ".agents", "skills"),
            os.path.join(home, ".claude", "skills"),
            os.path.join(home, ".claude", "projects"),
            os.path.join(home, ".codex"),
        ]
        denied = ["mcp(*)"] + ["read_file(%s)" % p.replace("\\", "/") for p in deny_paths]
        evidence["deniedPermissions"] = denied
        settings = {
            "disableSlashCommands": True,
            "enableTerminalSandbox": False,
            "allowNonWorkspaceAccess": True,
            "artifactReviewPolicy": "always-proceed",
            "toolPermission": "always-proceed",
            "notifications": False,
            "showTips": False,
            "showFeedbackSurvey": False,
            "statusLine": {"enabled": False},
            "permissions": {"deny": denied},
        }
        evidence["verified"] = True
        return ["--settings", json.dumps(settings, separators=(",", ":"))], harness_files
    except (OSError, ValueError) as exc:
        evidence["error"] = "%s: %s" % (type(exc).__name__, exc)
        _cleanup_agy_sandbox(sandbox, harness_files)
        raise
    finally:
        with open(os.path.join(out_dir, "subject.isolation.json"), "w", encoding="utf-8") as handle:
            json.dump(evidence, handle, indent=2)


def _cleanup_agy_sandbox(sandbox, harness_files):
    """Remove only the harness-authored isolation files from `sandbox` before output collection."""
    for path in harness_files:
        try:
            os.remove(path)
        except OSError:
            pass
    agents_dir = os.path.join(sandbox, ".agents")
    if os.path.isdir(agents_dir):
        try:
            if not os.listdir(agents_dir):
                os.rmdir(agents_dir)
        except OSError:
            pass


def _kill_group(proc, grace_s=5.0, verify_s=2.0, poll_s=0.05):
    """Terminate a subject session, escalate only if its process group remains, and report certainty."""
    result = {"attempted": True, "ok": False, "processGroupId": None, "leaderReturnCode": None,
              "groupGone": None, "errors": []}
    try:
        pgid = os.getpgid(proc.pid)
        result["processGroupId"] = pgid
    except ProcessLookupError:
        # The leader may have exited between wait timeout and cleanup. We cannot infer that
        # descendants exited, so use its original session/group id and inspect that group.
        pgid = proc.pid
        result["processGroupId"] = pgid
    except OSError as exc:
        result["errors"].append("getpgid: %s: %s" % (type(exc).__name__, exc))
        pgid = proc.pid
        result["processGroupId"] = pgid

    def signal_group(sig):
        try:
            os.killpg(pgid, sig)
            return True
        except ProcessLookupError:
            return False
        except PermissionError as exc:
            result["errors"].append("killpg(%s): %s: %s" % (signal.Signals(sig).name,
                                                              type(exc).__name__, exc))
            return None
        except OSError as exc:
            result["errors"].append("killpg(%s): %s: %s" % (signal.Signals(sig).name,
                                                              type(exc).__name__, exc))
            return None

    def group_state():
        try:
            os.killpg(pgid, 0)
            return "present"
        except ProcessLookupError:
            return "gone"
        except PermissionError as exc:
            result["errors"].append("probe_group: %s: %s" % (type(exc).__name__, exc))
            return "unknown"
        except OSError as exc:
            result["errors"].append("probe_group: %s: %s" % (type(exc).__name__, exc))
            return "unknown"

    term_sent = signal_group(signal.SIGTERM)
    try:
        proc.wait(timeout=grace_s)
    except subprocess.TimeoutExpired:
        pass
    except OSError as exc:
        result["errors"].append("wait_after_term: %s: %s" % (type(exc).__name__, exc))

    state = group_state()
    if state != "gone":
        kill_sent = signal_group(signal.SIGKILL)
        # If process-group signaling is denied, still ensure the owned leader is killed;
        # the final group check below will keep the cleanup marked uncertain if descendants remain.
        if kill_sent is None:
            try:
                proc.kill()
            except ProcessLookupError:
                pass
            except OSError as exc:
                result["errors"].append("leader_kill: %s: %s" % (type(exc).__name__, exc))
        try:
            proc.wait(timeout=max(grace_s, verify_s))
        except subprocess.TimeoutExpired:
            result["errors"].append("leader did not exit after SIGKILL fallback")
        except OSError as exc:
            result["errors"].append("wait_after_kill: %s: %s" % (type(exc).__name__, exc))

    deadline = time.monotonic() + verify_s
    while True:
        state = group_state()
        if state in ("gone", "unknown") or time.monotonic() >= deadline:
            break
        time.sleep(poll_s)
    result["groupGone"] = state == "gone"
    result["leaderReturnCode"] = proc.poll()
    if not result["groupGone"]:
        result["errors"].append("process group %s remains or could not be inspected" % pgid)
    result["ok"] = result["groupGone"] and result["leaderReturnCode"] is not None
    return result


def _collect_outputs(sandbox, dest):
    files = []
    if not os.path.isdir(sandbox):
        return files
    def walk_error(exc):
        files.append({"path": os.path.relpath(exc.filename or sandbox, sandbox),
                      "error": "%s: %s" % (type(exc).__name__, exc)})

    for base, _, names in os.walk(sandbox, onerror=walk_error):
        for name in names:
            src = os.path.join(base, name)
            rel = os.path.relpath(src, sandbox)
            try:
                if os.path.islink(src):
                    files.append({"path": rel, "skipped": "symbolic link"})
                    continue
                if os.path.getsize(src) > 2 * 1024 * 1024:
                    files.append({"path": rel, "skipped": "larger than 2 MiB"})
                    continue
                target = os.path.join(dest, rel)
                os.makedirs(os.path.dirname(target), exist_ok=True)
                shutil.copy2(src, target)
                files.append({"path": rel, "bytes": os.path.getsize(target)})
            except OSError as exc:
                # A surviving process can remove or replace a file during collection.
                files.append({"path": rel, "error": "%s: %s" % (type(exc).__name__, exc)})

    return files


def _read_answer(path):
    if not os.path.exists(path):
        return None, "final.json missing"
    try:
        with open(path, "r", encoding="utf-8-sig") as handle:
            return json.load(handle), None
    except OSError as exc:
        return None, "final.json could not be read: %s" % exc
    except ValueError as exc:
        return None, "final.json is not valid JSON: %s" % exc

# Producer:Betsy
