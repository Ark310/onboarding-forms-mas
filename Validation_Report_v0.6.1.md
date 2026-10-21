# Debug and verification — v0.6.1

## Evidence from the supplied live run
First lookup completed after approximately 520 seconds, after 30 tickets, 178 text items, 12 images and eight text-review batches. It did not remain hung in that run. Forty-three items failed FidelityCheckFailed; this means the validator could not prove redaction-only changes, not that all those items necessarily contained unremovable PII. Second lookup returned zero rows across 12 searches; it never reached PII review. Screenshot of ticket 1042 supplies a conditional re-upload suggestion while investigation was ongoing, not a verified resolution.

## Code findings and corrections
Query cap could starve broad single-word fallbacks. Query scoring did not normalize submit/submission. Search filled only one text field without explicitly clearing the other. Full-text model redaction created avoidable fidelity failures. Useful classifications were selected without an additional product-context exclusion. CS instructions conflicted over source IDs and screenshot capability. Image and text review phases processed serially.

The exact query strings and discarded model outputs from the user's run were not supplied. Stale filters and specific query choices are plausible failure mechanisms corrected in code, not claimed as observed causes in that authenticated session. Screenshot 1042 was inspected; no authenticated portal access occurred here.

## Verification
Release solution build: zero warnings/errors. Workflow, KB contract, privacy, ReadMe and browser-readiness interface suites rerun. New regression tests exercise submission word variants, context mismatch exclusion, exact-span redaction with preserved uncertainty, repeated identities, invented/overlapping spans, unknown placeholders, correlation checking and two-call concurrency. Fixtures use invented identities and product wording. External semantic-model decisions are stand-ins; these are not live model accuracy measurements.

Remaining live checks: normal question retrieves ticket 1042, the model identifies the workaround accurately, page filters reset across /new, Windows startup and observed end-to-end latency. No claim that these passed. Local name/organization detection retains two documented gaps; model span review is still probabilistic. Full real-browser UI testing was not rerun; UI code is unchanged.

Executed passing counts: 77 workflow, 16 KB contract, 98 privacy, 16 ReadMe, 5 browser-readiness interface checks; total 212. Two known local name-detection gaps are reported separately.
