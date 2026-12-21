# MoscoGame.Alexa — experimental native worker
This is an isolated .NET 10 implementation of the **server-side personal Echo connector**.
It does not replace the legacy connector automatically. It uses no Node runtime or external intermediary,
no HTTP listener, no Amazon password, and no MFA seed. The unofficial Amazon protocol can change.
The authentication identity is separate from the Italian marketplace. The browser remains on Amazon;
the operator supplies the final redirect privately in the interactive terminal. Do not send it to anyone.
PKCE is generated per enrollment and is held only in memory. Persisted credentials are encrypted
with AES-GCM; cookie and CSRF refresh is in memory. The refresh token grants access to a broad Amazon web session, not a least-privilege Echo-only permission. An administrator with access to the profile and key can recover it. The runtime scopes its operational cookies to the Alexa host and excludes tracking cookies; this does not narrow the upstream token's authority. The enrollment mimics an unofficial app protocol which the provider may change or block.
Revocation removes the local profile and reports that remote revocation is unverified. Remove the corresponding device/app authorization directly in your Amazon account. No unverified remote deregistration endpoint is called. The `forget` command requires confirming that manual step first.
Optionally set `MOSCO_ECHO_KEY_DIR` to an absolute, separately backed-up mounted directory on the trusted server; create a subdirectory named for each alias, mode 0700 owned by the container's application UID, before pairing. Use the same setting for all lifecycle commands. Never switch an existing profile to a different key location without preserving its key. This separation limits accidental co-disclosure in volume backups, not a malicious host administrator.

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

## Selecting a speaker or an audio group

With no game running, use an interactive SSH terminal on the server and run
`bash deploy/echo-native.sh select salotto`. The command stops that worker, lists
online audio devices and groups Amazon exposes, and restarts the worker after the
selection. Enter the number and confirm with `SI`. An empty answer keeps the current
selection. The encrypted profile keeps its existing registration and MoscoGame pairing.
An optional `MOSCO_ECHO_IMAGE` overrides the game image only for this invocation and
must pin the MoscoGame GHCR image by SHA-256. Keep the same override for subsequent
`select` or `start` calls until the main deployment is updated.

Try an individual Echo first. For a home theater, explicitly select the group marked
`[gruppo]` if available. All speakers in that group may play. No automatic redirection
from a speaker to its group is performed. When Amazon provides a group identifier
during a round it must match the selected group. A group that is absent from the device
list or lacks playback metadata may be usable only via the Alexa app.

## Owner controls in the web app

With the native connector and a matching server release, open **Le mie risorse → Telecomando Echo**.
**Cambia uscita** shows the online Echo devices and audio groups on the linked account.
The MoscoGame owner of this remote is therefore trusted to see their names and to control them.
Only the names, group/current flags and random two-minute selection keys leave the connector.
Confirm the intended output. The connector checks availability again and saves the selection
in the encrypted local profile. Music already playing on another device stays there.
The terminal command above remains available. No Amazon login is required for a switch.

Save one `Title - Artist` pair per line. **Ascolta** requests this exact entry on Amazon Music.
**Riproduci tutti** follows the saved order. **Mescola e riproduci** uses each entry once in a
shuffled order. List navigation and Alexa queue controls are separate. A successful search
alone does not confirm playback. The connector reads the player's status and compares both
title and artist, with case, punctuation and accent normalization. Wrong versions, missing
metadata and non-Amazon sources can prevent confirmation. Verify the sound on the speaker.

For automatic transitions, keep the page open and active. The browser asks for the next track
near the end of the current one. The connector checks the previous session and live playback
before advancing. A game, output change, pause or a different recording interrupts the sequence.
Closing the page or ending a sequence does not stop Alexa's own queue. Use **Pausa audio**.
The game timer and the game playlist remain independent of auditions.

## Manual playback comparison

If playback still differs at the end of verification, the private control panel shows the
requested and observed title and artist side by side. Only manual track commands with
`compare` enabled can receive this response. The queue stops advancing. The saved songs
are unchanged and playback may continue. The comparison is never sent to the game,
printed to logs or written to the database.

## Slow Echo starts

Each game start submits a single title and artist search. After Alexa accepts it,
the connector checks playback immediately and allows up to 15 seconds for matching metadata.
Only status reads are retried after transient transport failures. Search submission has its own six-second limit. During a game
the worker keeps polling the regia and cancels a stale start if the command, round, window
or track changes. The five-second liveness check stays active. The server allows 25 seconds
overall for an Echo game start, including network transit. Listening time starts only after
confirmation and the two-second position tolerance still applies. The game allows four seconds for a pause after
a buzz. It waits for two consistent, stationary PAUSED readings before the answer clock runs.
During confirmed listening, an advancing playhead on the same unmuted track can outlast a
stale PAUSED flag. This observation alone can never acknowledge a new play or resume.
Update the server and native worker together.

If a requested track stays paused at the start or during listening, the worker can send
one PlayCommand for that activity. It requires two consistent snapshots, the same unmuted
track, a position within one second and a fresh poll for the same command, window, activity
and track. A player buzz or a pause in the game cancels the recovery. Use the game controls
for intentional pauses. There is no second search or seek.

## Italian playback and command errors

At session startup and refresh the worker reads `/api/endpoints` on the Italian Alexa site.
It accepts only the exact HTTPS website API origins for `alexa.amazon.it` and
`eu-api-alexa.amazon.it`. If discovery fails or declares a different marketplace or
unknown URL, the worker keeps the Italian site. It never follows redirects or replays
a command against another host after a 404.

For a previously paired Echo, run `bash deploy/echo-native.sh start salotto` after
updating the image. No new enrollment is needed if the profile is valid. Check the
API hostname in the startup log and try pause on an active Amazon Music stream on the
selected speaker. A reported `UnsupportedProvider` warrants checking the playback
source and the selected output device in the Alexa app. Share only the operation,
host and status, never the login URL or credentials.

## Validation
```sh
dotnet run --project tools/alexa-dotnet -- self-test
```
The self-test is offline: redirect validation, origin validation, player parsing,
normalization, authenticated profile encryption and mock HTTP enrollment, cookie exchange,
CSRF, device discovery, Italian music validation and pause serialization. Amazon enrollment and actual
device playback must be tested separately with the owner's account and Echo.
No external packages are required. The old local-PC catalog connector is unchanged.
The optional [Italian development Skill](../alexa-skill/README.md) adds one fixed launch command on a paired, single Echo.
The phone chooses voice or text per answer. The worker accepts no arbitrary speech, microphone input or transcriptions.
Amazon sends signed requests to the game server. Keep the invocation name in sync with the fixed Italian launch command.

## Protocol references
Independent implementation informed by publicly documented/source-visible behavior:
- https://github.com/superbeetle1973/alexapy-secure (Apache-2.0): browser enrollment / PKCE design
- https://github.com/Apollon77/alexa-cookie (MIT): cookie exchange and CSRF lifecycle
- https://github.com/Apollon77/alexa-remote (MIT): player and music operation protocol
- https://github.com/buddyh/alexa-cli (MIT): separate login and marketplace domains
No upstream files vendored. Keep these references when maintaining the protocol.
