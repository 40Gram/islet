#!/usr/bin/env bash
# Installs the NetBond server on a Linux VPS (Ubuntu/Debian/...), as a service that starts by itself.
# Usage: put this file next to "netbond-server" and run:  sudo bash install-server.sh [port]
set -e
PORT="${1:-7443}"
DIR=/opt/netbond
cd "$(dirname "$0")"
if [ ! -f netbond-server ]; then echo "netbond-server not found next to this script"; exit 1; fi
if [ "$(id -u)" != 0 ]; then echo "Run with sudo"; exit 1; fi

mkdir -p "$DIR"
install -m 755 netbond-server "$DIR/netbond-server"
id netbond >/dev/null 2>&1 || useradd --system --home "$DIR" --shell /usr/sbin/nologin netbond
if [ ! -f "$DIR/netbond-server.json" ]; then
  # the first start of the service creates your first key in this file
  printf '{ "Port": %s, "AllowPrivateTargets": false, "Keys": [] }\n' "$PORT" > "$DIR/netbond-server.json"
fi
chown -R netbond:netbond "$DIR"
chmod 600 "$DIR/netbond-server.json"

cat > /etc/systemd/system/netbond.service <<UNIT
[Unit]
Description=NetBond bonding server
After=network-online.target
Wants=network-online.target

[Service]
User=netbond
Environment=NETBOND_CONFIG=$DIR/netbond-server.json
Environment=DOTNET_GCHeapHardLimit=0x20000000
ExecStart=$DIR/netbond-server
Restart=on-failure
RestartSec=2
LimitNOFILE=65535
NoNewPrivileges=true

[Install]
WantedBy=multi-user.target
UNIT

# better throughput on long mobile paths
cat > /etc/sysctl.d/90-netbond.conf <<SYS
net.core.default_qdisc=fq
net.ipv4.tcp_congestion_control=bbr
net.core.rmem_max=16777216
net.core.wmem_max=16777216
SYS
sysctl --system >/dev/null 2>&1 || true

if command -v ufw >/dev/null 2>&1 && ufw status | grep -q active; then ufw allow "$PORT"/tcp; ufw allow "$((PORT+1))"/tcp; fi

systemctl daemon-reload
systemctl enable --now netbond
sleep 2
echo
echo "NetBond server is running on port $PORT."
echo "Your key (enter it in NetBond on your PC):"
runuser -u netbond -- env NETBOND_CONFIG="$DIR/netbond-server.json" "$DIR/netbond-server" keys
echo
echo "Make a key for a friend:  sudo runuser -u netbond -- env NETBOND_CONFIG=$DIR/netbond-server.json $DIR/netbond-server add-key NAME && sudo systemctl restart netbond"
echo "Log:                      journalctl -u netbond -f"
