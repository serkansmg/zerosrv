# ZeroSrv

A clean web panel and controller for your own ZeroTier networks. An alternative to ztncui.

Source code and issues: [github.com/serkansmg/zerosrv](https://github.com/serkansmg/zerosrv)

- Create networks, approve devices or add them by ID, set names and fixed addresses
- IP ranges, routes, DNS, IPv6, and traffic rules in ZeroTier's own language
- Encrypted backup and restore; network IDs stay the same and devices reconnect by themselves
- Export and import of a single network's settings and rules
- Three roles, per-network access and two-step sign-in (TOTP)
- Ban devices you do not know
- Approve, ban or remove many devices at once
- English and Turkish, light and dark, works on phones
- Moves networks, members and names over from ztncui

Platforms: `linux/amd64`, `linux/arm64`

## Tags

| Tag | |
|---|---|
| `2.4.1` | The current version. Use this one. Search finds everything the lists show, every column sorts, and the member list has a refresh button. |
| `2.4.0` | The previous version. The same setup and data. |
| `2.3.0`, `2.2.1` | Earlier versions. The same setup and data. |
| `2.2.0` | The same features. On a new Linux server the controller could crash once on its first start. |
| `2.1.0`, `2.0.0` | Earlier versions, with Docker volumes. See "Updating". |
| `latest`, `1.0.0` | The old version. **Do not replace it with 2.x in place:** the setup and the data are different. |

## Why two containers?

| Container | What it does |
|---|---|
| `controller` | ZeroTier itself. Holds your networks and talks to the devices on UDP 9993. |
| `web` | The panel you open in the browser. |

- **The networks do not depend on the panel.** You can restart or update `web`, and devices stay connected.
- **The panel is kept away from the identity.** It can read the controller's files but not change them, and the controller has no web page to attack.
- **ZeroTier has its own licence.** We do not distribute it, so the `controller` image is built by Docker on your server; `web` is downloaded ready to run.

Both run inside Docker. Nothing is installed on the server itself.

## Install

You need a server with Docker Compose, and UDP port 9993 open.

**1.** Make a folder with these two files, and set `ADMIN_PASSWORD`:

`compose.yaml`

```yaml
name: zerosrv

services:
  controller:
    build: .
    restart: unless-stopped
    ports:
      - "9993:9993/udp"           # devices connect here; open it in your firewall
    volumes:
      - ./data:/data

  web:
    image: smgteknik/zerosrv:2.4.1
    restart: unless-stopped
    depends_on: [controller]
    ports:
      - "127.0.0.1:8080:8080"     # the panel, only from this machine
    environment:
      ADMIN_USER: admin
      ADMIN_PASSWORD: ""          # at least 12 characters
      TZ: Europe/Istanbul
    volumes:
      - ./data:/data
      - ./data/controller:/data/controller:ro
```

`Dockerfile`

```dockerfile
# The ZeroTier controller. ZeroTier is installed inside this image, from its own repository.
FROM debian:trixie-slim
COPY --from=smgteknik/zerosrv:2.4.1 /controller /usr/local/bin
RUN install-zerotier 1.16.2
HEALTHCHECK CMD ["controller-health"]
CMD ["controller"]
```

**2.** Start it. The first time takes a few minutes, because Docker builds the controller image and downloads ZeroTier into it. Nothing is installed on the machine itself:

```bash
docker compose up -d
```

**3.** Open http://localhost:8080 and sign in. The panel is reachable only from the server itself; for other computers, see "HTTPS".

**4.** Create a network, join it from a device, and approve the device in the panel.

Everything is kept in the `data` folder next to these files: networks, identity, panel users. **Losing it means losing all networks.** To keep it somewhere else, change `./data` in all three places.

## Settings

All under `environment` of `web`.

| Name | |
|---|---|
| `ADMIN_USER`, `ADMIN_PASSWORD` | The first administrator. Used once, while there are no users; you can delete the password after the first start. At least 12 characters; write `$$` for `$`. If empty, `docker compose logs web` shows a setup code instead. |
| `TZ` | Time zone of the times shown. |
| `TRUSTED_PROXIES` | Only behind a reverse proxy: its address ranges, separated by commas. |

For another ZeroTier version, change the number in `Dockerfile` and run `docker compose up -d --build`.

## HTTPS

Do not open port 8080 to the internet; put a reverse proxy in front. Add this under `environment` and run `docker compose up -d`:

```yaml
      TRUSTED_PROXIES: 172.16.0.0/12,192.168.0.0/16
```

Caddy, with an automatic certificate:

```
zerotier.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

nginx (the panel needs WebSocket):

```nginx
location / {
    proxy_pass http://127.0.0.1:8080;
    proxy_http_version 1.1;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_read_timeout 1h;
}
```

Turn on two-step sign-in under Settings if the panel is reachable from the internet.

## Backup

Settings → Backup downloads the identity, networks, members and rules as one encrypted file. Panel users are not included. Make one after setup and keep it, with its password, away from the server.

To move to another server: stop the old one, install ZeroSrv on the new one, restore the file under Settings. Never run two controllers with the same identity.

The settings and rules of a single network can be exported and imported on the network's Settings tab.

## Moving from ztncui

Networks, members and names move over, and nothing has to be done on the devices. The old files are only read.

Stop ztncui and its ZeroTier, make sure they do not start again by themselves, and wait a minute. Then run this in the ZeroSrv folder, with the paths of the old `zerotier-one` folder and ztncui's `etc` folder:

```bash
docker compose run --rm --user root -v /var/lib/zerotier-one:/import/zerotier:ro -v /opt/key-networks/ztncui/etc:/import/ztncui:ro web import-ztncui
```

```bash
docker compose up -d
```

Devices come back within about five minutes. To go back, run `docker compose down` and start ztncui again.

## Updating

Change the version in `compose.yaml` and `Dockerfile`, then:

```bash
docker compose up -d --build
```

From 2.0 or 2.1, the data has to move from Docker volumes to the folder once. Run `docker compose down` with the old file, put the two new files in its place, and copy:

```bash
docker run --rm -v zerosrv_controller-data:/controller:ro -v zerosrv_web-data:/web:ro -v ./data:/data debian:trixie-slim sh -c "cp -a /controller /web/. /data"
```

```bash
docker compose up -d --build
```

The old volumes stay as they are. Do not start the old version again once the new one runs.

## Locked out?

```bash
docker compose exec web zerosrv reset-password USERNAME
```

```bash
docker compose exec web zerosrv reset-2fa USERNAME
```

## Old version (`latest`, `1.0.0`)

No longer developed. It runs as a single container with extra privileges:

```bash
docker run -d --name zerosrv --cap-add NET_ADMIN --cap-add SYS_ADMIN --device /dev/net/tun -p 5080:5000 -p 9993:9993/udp -e ZEROSRV_ADMIN_USERNAME=admin -e ZEROSRV_ADMIN_EMAIL=you@example.com -e ZEROSRV_ADMIN_PASSWORD=your-own-password -v zerotier-data:/var/lib/zerotier-one -v zerosrv-data:/app/data smgteknik/zerosrv:1.0.0
```

Always set `ZEROSRV_ADMIN_PASSWORD`: without it, a publicly known default is used.

## Licence

ZeroSrv is MIT licensed. This image does not contain ZeroTier: the controller image, which Docker builds from the `Dockerfile` above, gets it from ZeroTier's official repository, under ZeroTier's licence, which has separate terms for commercial use of the network controller. Following them is your responsibility. ZeroSrv is not affiliated with ZeroTier, Inc.
