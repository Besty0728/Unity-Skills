# Context benchmark

Run from the repository root against an isolated UnitySkills Editor. Set `INSTANCE_ID` to its ID from `GET /health`. The sampler checks that identity before collecting any data and pins each request with `X-Expect-Instance`. It accepts HTTP loopback addresses with explicit ports and disables proxies and redirects.

```sh
python3 -B eval/context_benchmark.py \
  --base-url http://127.0.0.1:8090 \
  --expect-instance "$INSTANCE_ID" \
  --output eval/runs/context-baseline.jsonl
```

By default the sampler sends only GET requests. It measures the initial handshake separately. Pass one or more `--case` options to select groups, or omit them for all four.

| Group | Measurements |
|---|---|
| `root-docs` | The local shipped SKILL.md, directory, v2 summary and full v2 schema |
| `signatures` | Twenty separate complete signatures and the same twenty with `notes=0`. Use `--variant full` or `--variant no-notes` to select one set. |
| `schema-merge` | Three selectors in one request, with and without parameter notes |
| `recommend-top` | Three intents with `schemaScope=top` and with the default scope |

Use `--include-dryrun` to also issue one explicit v2 batch preview. Set `--skill-root` to the directory containing the matching SKILL.md when testing an exported package. The checkout supplies HEAD and the number of changed paths. Override the commit label with `--git-sha` for a frozen revision. The sampler reads the mode, surface and token level from the Editor. The optional `--model` label is metadata only.

Each JSONL row records wire bytes, decoded bytes, elapsed time and the decoded body's token count. The optional `tiktoken` package uses `o200k_base` by default. Missing tokenizers leave counts null. Model usage, actual tool output shown to a model and task completion stay null until independently measured. Check `verification_ok`, `missing_selectors` and `top_selectors` before comparing sizes. A restricted profile can hide actions.

The sampler exits nonzero for a failed request, invalid JSON, a business error or a missing local document. It never retries writes. Each run appends to the requested file without saving response bodies or local project paths. Use ignored `eval/runs/` for local data.

## Compare actual model sessions

Use `context_compare.py` on two scored run directories. Each directory must contain both CSV files below. Multiple arms may share a directory. The HTTP sampler alone cannot produce these records.

```sh
python3 -B eval/context_compare.py \
  --before eval/runs/previous --before-arm Blue \
  --after eval/runs/current --after-arm New --require-all
```

- `sessions.csv` has one row per `arm,group,rep`. Include `slot,initial_state,token_preset,rc,n,pass,http,bytes,tool_body_o200k,input,cached,uncached,output`. Use a stable digest of starting objects for `initial_state`, the process exit code for `rc`, decoded HTTP response bytes for `bytes`, and the tokenizer count of the actual tool response text for `tool_body_o200k`. Record host usage with cached input included in input.
- `checks.csv` has one row per `arm,group,rep,id` with `slot,evidence,ok`. Use lowercase `true` or `false`. A pass needs both the required output and independent evidence. Run the same scoring rules on each side.

With `--require-all`, any failed candidate check exits 1 after printing the full comparison, even if both arms failed that check or saved tokens. Invalid input exits 2. Omit the flag for report-only use. Include preflight, full-detail recovery and protected-state invariants as separate checks if they are part of a task. The gate can only assess the checks supplied.

The comparison rejects incomplete pairs, inconsistent counts, duplicate keys, and differences in the starting digest or preset. It reports lost and gained checks individually. The median uses per-pair percentage changes, excluding zero denominators and counting the remaining pairs. A missing denominator prevents a positive budget verdict. Retained checks, full candidate success and the tool-output target are separate verdicts. Inspect permission and preview traces, unintended writes, cache conditions and billing separately before release. Keep the model, instructions outside the tested template, tool constraints and task definitions fixed. Log any differences.
