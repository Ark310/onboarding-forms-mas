# v0.6.0 verification
Release build: zero errors and warnings.
63 workflow checks, 16 KB contract checks and 98 privacy checks passed; two existing local name-detection gaps remain. New checks cover sanitized historical cause handoff without resolution promotion and complete heartbeat frames/cancellation. Model semantic behavior is tested with stand-ins, not live customer records.

Changes: preserve SUSPECTED_CAUSE handoffs, preserve public provider names in PII instructions, report content-free blocking reasons including question rejection, emit progress every ten seconds, reduce client wait from 40 to 12 minutes. Existing worker budget remains ten minutes; browser calls are cooperatively cancelled, not forcibly terminated. Heartbeat means transport alive, not proof of browser progress.

Not verified here: authenticated live portal retrieval, the precise cause of the supplied PRIVACY_BLOCKED run, Windows GUI restart and new live model responses. No claim that the user's exact stalled run was reproduced. The attached screenshot was absent at its supplied local path. Existing UI retained; no new rendered-browser QA performed.

No privacy gate or write restriction was removed. Portal read-only workflow guard remains unchanged. New version requires stopping old worker before launch because the pipe protocol now includes progress frames. Source-only ZIP excludes runtime output, profiles, credentials and customer records.
