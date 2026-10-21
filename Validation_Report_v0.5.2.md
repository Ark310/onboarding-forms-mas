# v0.5.2 validation and diagnosis

## What the evidence establishes

The user's v0.5.1 logs establish that authentication succeeded and live searches ran. They do not reveal the actual normalized search phrase, result IDs or why the two known tickets were excluded. This release therefore does not claim a verified per-ticket root cause.

Source inspection established these failure mechanisms:
1. PortalFallback.SearchPhrase discarded distinctive feature/error context in favor of a tiny generic keyword list or the first two long words.
2. Retrieval used first result pages and the first five distinct URLs, without relevance ranking.
3. PortalEvidenceBridge forwarded only CONFIRMED_RESOLUTION. An enhancement request could never become a useful CS finding through that path.
4. Image content was never read. The download path used by inline image loading was blocked.
5. Public frontend code shows commentCount includes file posts. Comparing that count only to .comment-html-content can falsely mark image-bearing tickets incomplete.
6. The description uses bg_long_desc in the current frontend; the old selector list omitted it. The old value check also ignored populated textareas with empty InnerText.
7. A filtered text item over 2,000 characters was discarded wholesale; a total over 59 items failed the entire review bridge.

All seven mechanisms have changes in this release. Actual retrieval of the user's known tickets remains pending their logged-in run.

## Source grounding

Public frontend read on 2026-10-21, without authentication or ticket data:
- https://support.contoso.example/login
- main-PJP4TF3Y.js route imports
- chunk-GECWKTVS.js: description/comment search criteria, 25-row default, button title Next calling goToPage(currentPage+1)
- chunk-MDXKMBFR.js: bg_short_desc / bg_long_desc field mapping, file posts in commentCount, rendered post-card classes, inline-image display preference, downloadAttachment used for image blobs.

These are code-derived observations, not a substitute for runtime DOM/permission verification. The adapter verifies matching controls and reports failures.

Codex image flag was checked against the installed CLI help and the official CLI reference: https://developers.openai.com/codex/cli/reference/ . The fake-child process test checks attachment arguments/private temporary-file handling; it is not a real model vision test.

## Local validation

Build: .NET 10 Release, zero warnings, zero errors.

| Check group | Passed | Failed | Known gaps |
|---|---:|---:|---:|
| Workflow / schema / image / search regression checks | 53 | 0 | 0 |
| Coordinator KB contract checks | 16 | 0 | 0 |
| ReadMe connector checks | 16 | 0 | 0 |
| Portal privacy / guard / pipeline fixtures | 98 | 0 | 2 |
| Browser readiness logic with simulated browser interface | 5 | 0 | 0 |
| Process-level CS → KB → CS routing | 5 | 0 | 0 |

The two known gaps are deterministic person-name and organization-name detection. The private model review is required; tests do not prove perfect anonymization.

Initial regression run against the old behavior failed exactly three added checks: feature-preserving ID-verification query, workflow-context query, and enhancement evidence reaching CS. These pass after the changes. Additional checks cover more than 59 items, same-ticket image/fix handoff, fix-reported versus confirmed classification, uncertain-image withholding, chunk fidelity, image GET/POST/origin restrictions and preservation of KB steps/citations.

## Not verified here

- Full native Chrome fixture run: attempted but blocked because Google Chrome is not installed in this build environment. No claim that these browser fixtures passed.
- Windows command-window launch and same-user named-pipe integration: require the user's Windows machine.
- Live portal DOM pagination, image retrieval, completeness and the two known tickets: require authenticated portal access; not run here.
- Real PII, visual-reading and TicketChecker model quality on these records: not run here. Synthetic stand-ins verify code boundaries, not model accuracy.
- Live timing / recall benchmark: not measured. More coverage can take longer; bounded batching and image reuse reduce redundant work but are not a speed guarantee.

## Acceptance gate

Run the two cases in README_FIRST.md against the live portal. A passed build is not a passed retrieval test. Confirm the known enhancement and the screenshot-plus-fix ticket are retrieved and represented accurately. Report partial/unavailable data as such. An open enhancement cannot be called in progress without evidence; a historical developer fix cannot be called deployed/currently applicable without evidence.

The source ZIP excludes credentials, browser profiles, Codex state, raw portal content, findings, Runs, Output and build artifacts. v0.5.1 remains a separate rollback.
