{
    echo "=== Fecha ==="
    date

    echo "=== Sistema operativo ==="
    cat /etc/os-release
    uname -a

    echo "=== Procesador ==="
    lscpu

    echo "=== Memoria ==="
    free -h

    echo "=== .NET ==="
    dotnet --info

    echo "=== OpenSSL ==="
    openssl version

    echo "=== IPRoute2 ==="
    tc -V

    echo "=== Clocksource ==="
    cat /sys/devices/system/clocksource/clocksource0/current_clocksource

} > resultados/entorno.txt