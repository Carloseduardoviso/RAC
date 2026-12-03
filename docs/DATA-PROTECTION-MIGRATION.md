# Data Protection migration gate

The certificate overlay encrypts newly generated keys, not existing XML keys.
Do not activate it against the existing ring and declare encryption complete.

1. Provision a certificate and password through an authorized protected secret store; verify access independently.
2. Test a fresh encrypted ring in an isolated environment and verify recovery with the same certificate.
3. Obtain operator approval for session invalidation before switching to a fresh ring. Preserve the original ring in protected recovery storage, not in Git.
4. Use the key persistence and encryption overlays together. Validate API health, anonymous rejection, login and session persistence after recreation.
5. Verify all active key files are encrypted without printing their contents. Verify protected backup and certificate recovery.
6. If validation fails, restore the previous image and original ring with the previous configuration. Keep real and Testnet orders disabled.

No operational certificate or ring migration is authorized by this document alone.