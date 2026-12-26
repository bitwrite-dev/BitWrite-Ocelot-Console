# PE-08.02 — Publisher Trust Implementation

## Official publisher

- Publisher: BitWrite Official Publisher
- Subject: `CN=BitWrite Official Publisher, O=BitWrite`
- Fingerprint: `49422B6DAC08FDF0D43BC433313D3F3F062A3EDD774F55835408FAC348FB087D` (SHA-256 over DER certificate bytes)
- Validity: 2026-12-26 through 2031-12-25
- Trust is pinned to the exact author certificate fingerprint. The public certificate is shipped as product trust material.
- The certificate is self-signed; NuGet verification allows this exact pinned root while still requiring package signature and integrity validation.
- Private signing keys are never stored in source control or accepted by Control Plane.

## Verification

- Use NuGet package signature verification APIs; do not implement custom CMS verification.
- Author signatures are mandatory; unsigned, malformed, invalid, and unknown signer packages fail closed.
- NuGet signature integrity and the full `.nupkg` SHA-256 digest are separate mandatory checks.
- Unknown revocation status is allowed for offline operation; known invalid/revoked certificates remain rejected. No timestamp is required for V1; current certificate validity is required.

## Third-party trust

- Import public X.509 certificate only; reject private-key containers and certificates without Code Signing EKU.
- Import creates Pending state only. Explicit approval requires re-entering the exact reviewed SHA-256 fingerprint.
- The Control Plane stores the DER certificate and metadata in Redis; private keys are never accepted.
- Withdrawal changes the trust record to Withdrawn and retains audit/history.
- Import, approval, and withdrawal are recorded through the existing AuditLog repository.
- Only Approved, currently valid certificates are included in the trusted signer allow-list; Pending and Withdrawn certificates are excluded.

## Gateway verification

- The shared NuGet verifier accepts an explicit fingerprint allow-list and always includes the product-pinned Official Publisher.
- Control Plane import uses the current approved publisher fingerprints.
- Gateway-side trust material and verification wiring are still required; Control Plane verification must never be treated as sufficient evidence for Gateway execution.

## Scope

No public NuGet feed, CA, online trust service, private-key storage, or alternate activation path.
