## Summary & Root Cause
- **Related issue(s)**: Closes # / Fixes #
- **Root cause & scope**: Briefly explain why the bug happened or what capability this change adds, and which server platforms/files are touched.

## Testing Environment & Hardware
- **OS & Architecture**: (e.g., macOS Apple Silicon, Linux x86_64/ARM64, Windows 11 x64)
- **Tested with**:
  - [ ] Unit tests only
  - [ ] Real USB hardware (`VID:PID`, device name, client OS/version):

## AI-Assistance Disclosure
- [ ] No AI tools were used
- [ ] AI tools assisted — I have personally audited every line of the diff for concurrency, USB/IP protocol correctness, resource cleanup, and edge cases

## Verification Checklist
- [ ] Relevant test suites pass (`dotnet test -c Release`, `swift test` on macOS, Linux control suite checks)
- [ ] USB/IP wire-protocol (`endianness`, `actual_length`, ZLP, `CMD_UNLINK`), per-endpoint FIFO ordering, and locks audited
- [ ] No synthetic fallbacks masking real device or capture errors
- [ ] Regression/unit tests added for the new behavior or bug fix
- [ ] No hardcoded local paths, secrets, tokens, or personal data

> All pull requests require maintainer review and explicit approval before merging.
