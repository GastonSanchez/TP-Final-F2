#!/usr/bin/env bash

set -euo pipefail

export LC_ALL=C

# Ubicacion del repositorio
ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

cd "$ROOT_DIR"

# Configuracion experimental
REPETICIONES="${1:-30}"

DELAYS=(0 10 40)
MODOS=(nueva reutilizada handshake)

CLIENT_DLL="$ROOT_DIR/F2Cliente/bin/Release/net8.0/F2Cliente.dll"

# Validar cantidad de repeticiones
if [[ ! "$REPETICIONES" =~ ^[1-9][0-9]*$ ]] ||
   (( REPETICIONES > 10000 )); then
    echo "Cantidad de repeticiones invalida."
    exit 1
fi

# Directorio independiente por experimento
TIMESTAMP=$(date +%Y%m%d_%H%M%S)

OUTPUT_DIR="$ROOT_DIR/resultados/experimento_$TIMESTAMP"

mkdir "$OUTPUT_DIR"

CSV="$OUTPUT_DIR/resultados.csv"
LOG="$OUTPUT_DIR/ejecucion.log"
RTT_CSV="$OUTPUT_DIR/rtt.csv"

# Registrar la salida del experimento
exec > >(tee -a "$LOG") 2>&1

# Restaurar el entorno al finalizar
cleanup() {
    echo
    echo "Restaurando la configuracion de red..."

    if tc qdisc show dev lo | grep -q "qdisc netem"; then
        if ! sudo tc qdisc del dev lo root; then
            echo "ERROR: No se pudo eliminar NetEm."
            return 1
        fi
    fi

    echo "Configuracion de red restaurada."
}

echo "======================================"
echo " Experimento F2 - TLS 1.2 vs TLS 1.3"
echo "======================================"
echo "Fecha: $(date)"
echo "Repeticiones por serie: $REPETICIONES"
echo "Directorio: $OUTPUT_DIR"

# Solicitar permisos antes de comenzar
sudo -v

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

# Mantener activos los permisos de sudo
# durante la ejecucion del experimento
(
    while true; do
        sudo -n -v || exit
        sleep 60
    done
) &

SUDO_PID=$!

trap 'kill "$SUDO_PID" 2>/dev/null || true; cleanup' EXIT

# Compilar el cliente una sola vez
echo
echo "Compilando F2Cliente..."

dotnet build F2Cliente -c Release

# Inicializar registro de RTT
echo "delay_ms;rtt_objetivo_ms;rtt_medido_ms" > "$RTT_CSV"

# Contadores
BLOQUE=0
SERIE=0
TOTAL_SERIES=18

# Ejecutar los escenarios
for DELAY in "${DELAYS[@]}"; do

    echo
    echo "======================================"
    echo "Escenario NetEm: ${DELAY} ms"
    echo "======================================"

    # Configurar NetEm y medir RTT
    RTT=$("$ROOT_DIR/scripts/medir_rtt.sh" "$DELAY")

    RTT_OBJETIVO=$((DELAY * 2))

    echo "RTT objetivo: $RTT_OBJETIVO ms"
    echo "RTT medido: $RTT ms"

    echo "$DELAY;$RTT_OBJETIVO;$RTT" >> "$RTT_CSV"

    for MODO in "${MODOS[@]}"; do

        # Alternar el orden de los protocolos
        if (( BLOQUE % 2 == 0 )); then
            PROTOCOLOS=(tls12 tls13)
        else
            PROTOCOLOS=(tls13 tls12)
        fi

        for TLS in "${PROTOCOLOS[@]}"; do

            SERIE=$((SERIE + 1))

            echo
            echo "--------------------------------------"
            echo "Serie $SERIE/$TOTAL_SERIES"
            echo "TLS: $TLS"
            echo "Modo: $MODO"
            echo "RTT: $RTT ms"
            echo "--------------------------------------"

            dotnet "$CLIENT_DLL" \
                --tls "$TLS" \
                --modo "$MODO" \
                --repeticiones "$REPETICIONES" \
                --rtt-ms "$RTT" \
                --csv "$CSV"

        done

        BLOQUE=$((BLOQUE + 1))

    done

done

echo
echo "======================================"
echo "Experimento finalizado correctamente"
echo "======================================"
echo "Series completadas: $SERIE"
echo "Mediciones validas esperadas: $((SERIE * REPETICIONES))"
echo "CSV: $CSV"
echo "RTT: $RTT_CSV"
echo "Log: $LOG"
