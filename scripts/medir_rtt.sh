#!/usr/bin/env bash

set -euo pipefail

export LC_ALL=C

DELAY="${1:-0}"

# Validar el escenario solicitado
case "$DELAY" in
    0|10|40)
        ;;
    *)
        echo "Delay invalido. Utilizar 0, 10 o 40." >&2
        exit 1
        ;;
esac

# Configurar NetEm
if [[ "$DELAY" == "0" ]]; then
    if tc qdisc show dev lo | grep -q "qdisc netem"; then
        sudo tc qdisc del dev lo root
    fi
else
    sudo tc qdisc replace dev lo root netem delay "${DELAY}ms"
fi

# Esperar la estabilizacion
sleep 2

# Medir el RTT efectivo
PING_RESULT=$(ping -4 -c 10 -i 1 127.0.0.1)

# Mostrar el resultado completo por stderr
echo "$PING_RESULT" >&2

# Extraer el RTT promedio
RTT=$(echo "$PING_RESULT" | awk -F '/' '/^rtt/ {print $5}')

if [[ -z "$RTT" ]]; then
    echo "No se pudo obtener el RTT promedio." >&2
    exit 1
fi

# Devolver solamente el promedio por stdout
echo "$RTT"
