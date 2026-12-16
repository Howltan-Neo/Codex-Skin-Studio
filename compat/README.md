# Windows selector overrides

Studio ships its UI selectors in [windows/assets/selectors.json](../windows/assets/selectors.json), generated from [tools/selectors.json](../tools/selectors.json). Windows continues using these selectors when no signed override is available.

The optional `profile.json` at this location is only for a reviewed, signed override. The [client](../tools/compat-profile-client.mjs) rejects missing or invalid profiles and keeps the bundled selectors. A profile can only override known keys. It must pass the signature, schema, expiry, client version and revision checks.

Use the [profile builder](../tools/build-compat-profile.mjs) with an authorized offline signing key. Never commit private keys. For key rotation, first ship a client that trusts both public keys, then sign with the new key. Retire the previous public key in a later release.
