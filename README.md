# ZeroSrv

A simple, self-hosted ZeroTier network controller with a clean web panel. [Türkçe](README.tr.md)

![Networks](docs/images/networks.png)

- Create networks, approve members or add them by device ID, give them names and fixed addresses
- Change a network's IP range with one click; routes, DNS and IPv6 included
- Traffic rules in ZeroTier's own rule language, with tags and capabilities
- Encrypted backups; restoring keeps every network ID, so members reconnect on their own
- Export and import of a single network's settings and rules
- Three roles: administrator, operator, viewer; limited to chosen networks if you like. Optional two-step sign-in (TOTP)
- Ban a device you do not know: it gets no access and does not return to the list or to those waiting for approval
- English and Turkish, light and dark, works on a phone

## Install

You need a server with Docker Compose, and UDP port 9993 open. Put [compose.yaml](compose.yaml) and [Dockerfile](Dockerfile) in a folder, set `ADMIN_PASSWORD` in `compose.yaml`, and start it:

```bash
docker compose up -d
```

Open http://localhost:8080 and sign in. Everything is kept in the `data` folder next to these files.

Settings, HTTPS, updating and moving from ztncui are explained in [deploy/hub/README.md](deploy/hub/README.md). The panel image is on [Docker Hub](https://hub.docker.com/r/smgteknik/zerosrv).

## Why two containers?

| Container | What it does |
|---|---|
| `controller` | ZeroTier itself. Holds your networks and talks to the devices on UDP 9993. |
| `web` | The panel you open in the browser. |

- **The networks do not depend on the panel.** You can restart or update `web`, and devices stay connected.
- **The panel is kept away from the identity.** It can read the controller's files but not change them, and the controller has no web page to attack.
- **ZeroTier has its own license.** We do not distribute it, so the `controller` image is built by Docker on your server; `web` is downloaded ready to run.

Both run inside Docker. Nothing is installed on the server itself.

## Backup

Settings → Backup downloads one encrypted file with the controller's identity, networks, members and rules. Panel users are not included.

**Losing the identity means losing every network.** Make a backup after setup and keep it, with its password, off the server.

To move to another server: stop the old one, install ZeroSrv on the new one, and restore the file under Settings. Never run two controllers with the same identity. What was there before a restore stays in `data/controller/before-restore/`.

## Security

- The controller's management API is never published; only UDP 9993 is.
- Neither service runs as root. The controller container only sets the owner of the data folder as root when it starts.
- Every operation checks the user's role on the server, not only in the page.
- The panel image has no shell and no separate .NET installation.
- Blocking a member stops its traffic within seconds. The exception is the first two minutes after the controller starts: it does not know its members yet, and the blocked device may keep its connections for up to 30 minutes. If you blocked someone in that time, allow and block them again after two minutes.

### Locked out?

An administrator can reset another user's password or turn off their two-step sign-in under Users. If you are the only administrator, do it on the server:

```bash
docker compose exec web zerosrv reset-2fa USERNAME
```

```bash
docker compose exec web zerosrv reset-password USERNAME
```

## ZeroTier license

ZeroSrv does not contain ZeroTier. Docker builds the controller image on your machine and installs ZeroTier inside it from ZeroTier's official package repository. ZeroTier's own license applies to it, and the network controller has separate terms for commercial use. Complying with them is your responsibility.

ZeroSrv is not affiliated with ZeroTier, Inc. ZeroTier is their trademark.

## Development

```bash
dotnet run --project src/ZeroSrv.Web
```

Opens http://localhost:5199 with sample data; the setup code is `GELISTIRME`. Tests: `dotnet test ZeroSrv.slnx`.

## License

[MIT](LICENSE). Includes the [Inter](src/ZeroSrv.Web/wwwroot/fonts/Inter-LICENSE.txt) font (OFL 1.1) and [Lucide](src/SMG.BlazorComponents/Icons/LUCIDE-LICENSE.txt) icons (ISC).
