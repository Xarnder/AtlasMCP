# Tool reference

All times are Unix seconds. Sizes are bytes. Treat names as data. Use the returned scan_id for queries and job_id for cleanup status. A zero-based cursor defaults to 0. Follow next_cursor until null. Lists default to 20, duplicate groups to 10 and recommendations to 15. Query limits are 1–50. Views are normal, redacted and aggregate. Stable item IDs are derived from the indexed absolute path. Identity stamps are checked separately.

| Tools | Inputs and interpretation |
|---|---|
| get_server_health, get_storage_overview | Optional view. Runtime, SQLite, helper, roots and mounted volume statistics. |
| start_scan | Absolute roots array, depth 64 by default, exclusions by exact path or basename, hidden false, packages false, history true. Explicitly select local external roots. |
| get_scan_status, get_scan_summary, cancel_scan | scan_id. Poll to terminal state. Cancellation keeps available partial results. |
| list_scans | cursor and view. Saved and recent in-memory jobs. |
| get_largest_files, get_largest_folders, search_files, get_file_type_breakdown | scan_id plus optional filters, cursor, limit and view. Filters include text, min_bytes, extension including dot and sort by allocated, logical, modified or name. Nested folder totals overlap. |
| inspect_path | scan_id and item_id. Indexed metadata only. |
| compare_scans | before and after scan IDs, cursor and view. Logical changes by path, with a scope mismatch flag. |
| find_duplicates | scan_id, allow_content_reads true only with explicit opt-in, cursor and view. Compares locally. Up to 50 paths per group. First retained copy is protected. Evidence is session-local and replaced by the next comparison. |
| analyse_developer_storage | Cursor, Codex, VS Code, package managers, Git, Python, Xcode, Homebrew, Docker, Rust and .NET path hints. Keep state.vscdb, WAL and SHM. |
| analyse_ai_storage | ComfyUI, Hugging Face, Ollama, LM Studio, MLX, weights, checkpoints and LoRAs. Optional model_roots array, no inference of disuse. |
| analyse_media_storage | Originals, projects, proxies, exports, render caches and numbered image sequences. Groups are for reporting only. |
| analyse_application_storage | Bundle, support, cache, container and log groupings from path components. Associations are heuristic. |
| analyse_system_data | Indexed hints for caches, snapshots, backups, images and unclassified data. No private snapshot enumeration or exact Apple category reconciliation. |
| get_cleanup_recommendations | scan_id, optional target_bytes, filters, cursor, limit and view. Ranks verified duplicates first. Target is informational. Advice-only cache hints require app-specific review. |
| preview_cleanup | scan_id and candidate_ids array. Up to 100 distinct expanded files. Returns exclusions, totals and expiring plan_id if eligible. No filesystem mutation. |
| request_trash_review | plan_id once. Potentially destructive. Opens the native review and immediately returns job_id. Only a human final click in that window may authorize a move. |
| get_cleanup_status, cancel_cleanup | job_id. Check per-file outcomes and bytes moved. Cancellation stops pending work. A lost session can recover journal outcomes by job ID without recovering authority. |

All five analysis tools use the same scan_id, filters, cursor, limit and view arguments as search_files.

## Graphical analysis tools in 1.1

- create_analysis_selection takes scan_id and 1–20 unique file item_ids from a saved scan. Returns selection_id and a filename-free prompt. Valid for 24 hours, subject to history retention.
- inspect_selection takes selection_id, optional cursor and view. Returns five selected files per page, up to five indexed siblings each and hints. Follow page.next_cursor until null.
- submit_selection_report takes selection_id and findings. Supply every original item_id once. Each finding includes risk (low, uncertain or high), explanation and advice. Each text field accepts 1–800 plain characters. This writes a single local report and cannot initiate review.
- get_selection_report takes selection_id. Findings are null until a report arrives. The GUI polls while waiting.

Filters now include category (all, caches or apps) and sort oldest. Preview supports eligible Chrome and pip caches and previously supported verified duplicates. The GUI requires a low-risk assessment before offering review.
