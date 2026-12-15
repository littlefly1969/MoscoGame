# MoscoGame.Alexa — experimental native worker
This is an isolated .NET 10 implementation of the **server-side personal Echo connector**.
It does not replace the legacy connector automatically. It uses no Node runtime or external intermediary,
no HTTP listener, no Amazon password, and no MFA seed. The unofficial Amazon protocol can change.
The authentication identity is separate from the Italian marketplace. The browser remains on Amazon;
the operator supplies the final redirect privately in the interactive terminal. Do not send it to anyone.
PKCE is generated per enrollment and is held only in memory. Persisted credentials are encrypted
with AES-GCM; cookie and CSRF refresh is in memory. The host administrator can access the profile.
Revocation removes the local profile; remove the corresponding device authorization in Amazon as well.

## Trial
Use a build containing this branch. Stop the old Echo connector first. Do not connect two workers to one Echo.
Generate a new one-time Echo code in Regia. On the trusted Ubuntu server, run:
```sh
bash deploy/echo-native.sh pair salotto
bash deploy/echo-native.sh start salotto
bash deploy/echo-native.sh status salotto
```
No SSH port forwarding is required. The initial browser domain defaults to amazon.com; the
Italian alternative is experimental. Enter the resulting /ap/maplanding URL only in the hidden prompt.
Check that device discovery and manual controls work, then start a single-song round and
verify play, reservation/pause, resume, stop, disconnection, restart and revocation.
Never enable this on the production setup before that acceptance test.
Use stop/forget and the legacy connector to roll back. Profiles are intentionally incompatible.

## Validation
```sh
dotnet run --project tools/alexa-dotnet -- self-test
```
The self-test is offline: redirect validation, origin validation, player parsing,
normalization, authenticated profile encryption and mock HTTP enrollment, cookie exchange,
CSRF, device discovery, Italian music validation and pause serialization. Amazon enrollment and actual
device playback must be tested separately with the owner's account and Echo.
No external packages are required. The old local-PC catalog connector is unchanged.
Speech and push notifications are intentionally not exposed by this server worker:
the existing game contract requires only player polling and musical controls.

## Protocol references
Independent implementation informed by publicly documented/source-visible behavior:
- https://github.com/superbeetle1973/alexapy-secure (Apache-2.0): browser enrollment / PKCE design
- https://github.com/Apollon77/alexa-cookie (MIT): cookie exchange and CSRF lifecycle
- https://github.com/Apollon77/alexa-remote (MIT): player and music operation protocol
- https://github.com/buddyh/alexa-cli (MIT): separate login and marketplace domains
No upstream files vendored. Keep these references when maintaining the protocol.
