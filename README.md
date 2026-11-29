# TP Final F2 — TLS 1.2 frente a TLS 1.3

Medición experimental del rendimiento de TLS 1.2 y TLS 1.3 en comunicaciones HTTPS entre servicios .NET.

**Institución:** Universidad Nacional de General Sarmiento (UNGS)  
**Carrera:** Licenciatura en Sistemas  
**Materia:** Sistemas Operativos y Redes II  
**Docente:** Benjamín Chuquimango  
**Alumno:** Gastón Sanchez Salinas  
**Año:** 2026

## 1. Descripción del proyecto

Este repositorio contiene la implementación, las herramientas de automatización, las evidencias y los resultados experimentales correspondientes al Trabajo Final Integrador F2 de Sistemas Operativos y Redes II.

El trabajo estudia el impacto de la latencia de red y la reutilización de conexiones HTTP sobre el rendimiento de TLS 1.2 y TLS 1.3 en comunicaciones HTTPS entre servicios desarrollados con .NET 8.

Para ello, se implementaron dos aplicaciones: una API HTTPS desarrollada con ASP.NET Core y un cliente encargado de realizar mediciones bajo diferentes condiciones experimentales.

## 2. Objetivos

- Implementar y validar un entorno HTTPS compatible con TLS 1.2 y TLS 1.3.
- Medir el tiempo de establecimiento de conexiones TLS bajo diferentes condiciones de latencia.
- Comparar la latencia HTTP utilizando conexiones nuevas y reutilizadas.
- Automatizar la ejecución de los experimentos y el procesamiento de sus resultados.
- Contrastar las hipótesis planteadas mediante evidencia experimental.

### Hipótesis

- **H1:** TLS 1.3 reduce el tiempo de handshake de conexiones nuevas y esa ventaja depende del RTT.
- **H2:** Al reutilizar una conexión HTTP, la diferencia de latencia entre protocolos disminuye.

## 3. Tecnologías y herramientas

| Herramienta | Utilización |
|---|---|
| Ubuntu Desktop 24.04 LTS | Sistema operativo del laboratorio experimental. |
| Oracle VirtualBox | Virtualización del entorno. |
| .NET 8 | Desarrollo de las aplicaciones. |
| ASP.NET Core / Kestrel | Servidor HTTPS. |
| HttpClient | Medición de latencia HTTP. |
| TcpClient / SslStream | Medición aislada del handshake TLS. |
| OpenSSL | Generación de certificados y validación de protocolos. |
| tc / NetEm | Simulación de latencia de red. |
| ping | Medición del RTT efectivo. |
| Wireshark | Captura y análisis del tráfico de red. |
| Bash | Automatización de la campaña experimental. |
| Python | Procesamiento y análisis estadístico. |
| Pandas / Matplotlib | Generación de estadísticas y gráficos. |
| Git / GitHub | Control de versiones. |

## 4. Arquitectura

El laboratorio está compuesto por dos aplicaciones ejecutadas dentro de una misma máquina virtual Linux:

- **F2Api:** servidor HTTPS que expone el endpoint `GET /ping`, cuya respuesta es siempre `OK`.
- **F2Cliente:** aplicación de consola encargada de establecer conexiones, realizar solicitudes HTTP y medir los tiempos de negociación TLS.

La comunicación se realiza mediante la interfaz loopback (`lo`). Sobre esta interfaz se aplica NetEm para introducir retardos controlados sin depender de una red externa.

```text
+-----------------------------------------+
|            Ubuntu / VirtualBox          |
|                                         |
|  F2Cliente                 F2Api         |
|      |                       |          |
|      +---- HTTPS / TLS ------+          |
|             localhost:5001              |
|                   |                     |
|            Loopback / NetEm             |
|                                         |
+-----------------------------------------+
```

## 5. Estructura del repositorio

```text
TP-Final-F2/
├── F2Api/
│   ├── Program.cs
│   ├── appsettings.json
│   ├── F2Api.csproj
│   └── certs/
├── F2Cliente/
│   ├── Program.cs
│   └── F2Cliente.csproj
├── scripts/
│   ├── medir_rtt.sh
│   ├── ejecutar_experimento.sh
│   └── analizar_resultados.py
├── capturas/
├── resultados/
├── informe/
├── requirements.txt
├── .gitignore
└── README.md
```

## 6. Requisitos del entorno

Para reproducir las mediciones se requiere un entorno Linux dedicado, preferentemente una máquina virtual con Ubuntu 24.04 LTS.

El SDK de .NET 8 debe encontrarse instalado. Las herramientas adicionales pueden instalarse mediante:

```bash
sudo apt update
sudo apt install -y openssl iproute2 iputils-ping tcpdump wireshark python3 python3-venv
```

Verificar las instalaciones:

```bash
dotnet --info
openssl version
tc -V
python3 --version
```

Para el entorno de VirtualBox se recomienda utilizar KVM como interfaz de paravirtualización del sistema invitado Linux. Durante la calibración del laboratorio, esta configuración permitió obtener mediciones de RTT más estables.

El procesamiento de los resultados mediante Python también puede realizarse desde macOS, sin necesidad de ejecutar la máquina virtual.

## 7. Configuración del certificado HTTPS

Desde la raíz del repositorio, generar un certificado autofirmado destinado exclusivamente al laboratorio:

```bash
mkdir -p F2Api/certs

openssl req -x509 -newkey rsa:2048 -nodes -days 30 \
  -keyout F2Api/certs/localhost.key \
  -out F2Api/certs/localhost.crt \
  -subj "/CN=localhost" \
  -addext "subjectAltName=DNS:localhost"
```

Incorporar el certificado al almacén de confianza de Ubuntu:

```bash
sudo cp F2Api/certs/localhost.crt \
  /usr/local/share/ca-certificates/f2-localhost.crt

sudo update-ca-certificates
```

Kestrel se encuentra configurado para aceptar conexiones mediante TLS 1.2 y TLS 1.3 en el puerto 5001.

La clave privada del certificado no debe incorporarse al repositorio. La validación de certificados permanece habilitada durante las mediciones.

## 8. Ejecución de la API

Desde la raíz del repositorio:

```bash
cd F2Api
dotnet run -c Release
```

La API quedará disponible en:

```text
https://localhost:5001/ping
```

Para verificar su funcionamiento:

```bash
curl https://localhost:5001/ping
```

La respuesta esperada es:

```text
OK
```

### Validación de las versiones TLS

```bash
openssl s_client -connect localhost:5001 \
  -servername localhost -tls1_2 -brief </dev/null
```

```bash
openssl s_client -connect localhost:5001 \
  -servername localhost -tls1_3 -brief </dev/null
```

Estos comandos permiten identificar la versión del protocolo y la suite criptográfica negociada.

## 9. Ejecución del cliente

Compilar el cliente en modo Release:

```bash
dotnet build F2Cliente -c Release
```

El cliente admite los siguientes parámetros:

| Parámetro | Descripción |
|---|---|
| `--tls` | Versión del protocolo: `tls12` o `tls13`. |
| `--modo` | Modalidad: `nueva`, `reutilizada` o `handshake`. |
| `--repeticiones` | Cantidad de mediciones válidas solicitadas. |
| `--rtt-ms` | RTT efectivo medido, en milisegundos. |
| `--csv` | Ruta del archivo de resultados. |

Ejemplo de ejecución:

```bash
dotnet F2Cliente/bin/Release/net8.0/F2Cliente.dll \
  --tls tls12 \
  --modo nueva \
  --repeticiones 3 \
  --rtt-ms 0.04 \
  --csv resultados/prueba.csv
```

El RTT utilizado en este ejemplo es ilustrativo. Para las mediciones experimentales debe utilizarse el valor obtenido mediante `ping`.

### Modos de medición

**Nueva:** establece una nueva conexión TCP y TLS por cada solicitud HTTP.

**Reutilizada:** utiliza un único HttpClient para realizar solicitudes secuenciales sobre una misma conexión.

**Handshake:** mide exclusivamente el tiempo de negociación TLS mediante SslStream, excluyendo el establecimiento TCP y sin realizar solicitudes HTTP.

Los tres modos realizan un calentamiento previo que no se registra en los resultados. La reanudación de sesiones TLS se encuentra deshabilitada y las solicitudes HTTP utilizan exclusivamente HTTP/1.1.

## 10. Simulación de latencia

La simulación de latencia se realiza mediante NetEm sobre la interfaz loopback.

Se utilizan tres escenarios experimentales:

| Escenario | Retardo configurado | RTT objetivo |
|---|---:|---:|
| Local | 0 ms | Cercano a 0 ms |
| Intermedio | 10 ms | 20 ms |
| Alto | 40 ms | 80 ms |

El script `medir_rtt.sh` permite configurar el retardo y obtener el RTT promedio efectivo.

```bash
./scripts/medir_rtt.sh 0
./scripts/medir_rtt.sh 10
./scripts/medir_rtt.sh 40
```

El retardo permanece activo después de ejecutar el script.

Para restaurar las condiciones originales:

```bash
./scripts/medir_rtt.sh 0
```

**Importante:** NetEm modifica las condiciones de red de la interfaz loopback. Estos comandos deben ejecutarse únicamente dentro de un entorno de laboratorio dedicado.

## 11. Campaña experimental automatizada

El script `ejecutar_experimento.sh` automatiza la configuración de NetEm, la medición del RTT y la ejecución del cliente para cada condición experimental.

Previamente, otorgar permisos de ejecución:

```bash
chmod +x scripts/medir_rtt.sh
chmod +x scripts/ejecutar_experimento.sh
```

Con la API ejecutándose en una terminal independiente, iniciar una campaña piloto:

```bash
./scripts/ejecutar_experimento.sh 3
```

Para ejecutar la campaña definitiva:

```bash
./scripts/ejecutar_experimento.sh 30
```

La campaña definitiva comprende:

- 2 versiones del protocolo TLS.
- 3 escenarios de RTT.
- 2 modalidades de conexión HTTP.
- 1 modalidad de medición aislada del handshake.
- 30 observaciones válidas por condición.

| Tipo de medición | Condiciones | Observaciones |
|---|---:|---:|
| HTTP con conexión nueva | 6 | 180 |
| HTTP con conexión reutilizada | 6 | 180 |
| Handshake TLS | 6 | 180 |
| **Total** | **18** | **540** |

El orden de ejecución de las versiones TLS se alterna entre bloques para reducir posibles sesgos asociados al orden de las pruebas.

Cada ejecución genera un directorio independiente dentro de `resultados/`:

```text
experimento_YYYYMMDD_HHMMSS/
├── resultados.csv
├── rtt.csv
└── ejecucion.log
```

Al finalizar, el script elimina la configuración de NetEm.

## 12. Formato de los resultados

Las observaciones individuales se almacenan en archivos CSV separados por punto y coma.

```text
id;tls;modo;rtt_ms_medido;repeticion;latencia_http_ms;handshake_ms;exito;error
```

Las mediciones HTTP y las mediciones aisladas del handshake se almacenan en campos independientes.

Los errores se registran, pero no se contabilizan como observaciones válidas.

## 13. Análisis estadístico

El procesamiento de los resultados se realiza mediante Python, Pandas y Matplotlib.

Crear y activar un entorno virtual:

```bash
python3 -m venv .venv
source .venv/bin/activate
```

Instalar las dependencias:

```bash
pip install -r requirements.txt
```

Ejecutar el análisis indicando el directorio del experimento:

```bash
python scripts/analizar_resultados.py \
  resultados/experimento_YYYYMMDD_HHMMSS
```

El script valida los datos y calcula las siguientes estadísticas:

- Cantidad de observaciones.
- Media y mediana.
- Percentil 95.
- Desviación estándar muestral.
- Primer y tercer cuartil.
- Valores mínimos y máximos.
- Diferencias absolutas y porcentuales entre las medianas de ambos protocolos.

Los resultados se almacenan en el subdirectorio `analisis/` del experimento:

```text
analisis/
├── estadisticas.csv
├── comparacion_tls.csv
├── handshake.png
├── latencia_http.png
├── distribucion.png
└── diferencias_tls.png
```

Los archivos originales no son modificados durante el procesamiento. Los valores atípicos válidos se conservan en el análisis.

## 14. Resultados principales

La campaña experimental definitiva se completó con 540 observaciones válidas distribuidas en 18 condiciones experimentales.

Los resultados obtenidos muestran que la ventaja de TLS 1.3 en el establecimiento de conexiones aumenta conforme se incrementa el RTT.

En las conexiones HTTP nuevas, esta reducción se refleja en una menor latencia extremo a extremo bajo condiciones de mayor retardo. En cambio, al reutilizar conexiones, las diferencias entre ambos protocolos disminuyen considerablemente.

El análisis detallado, los gráficos, el contraste de hipótesis y las limitaciones del experimento se desarrollan en el informe técnico.

## 15. Evidencias experimentales

El directorio `capturas/` está destinado a las evidencias del tráfico de red obtenidas mediante Wireshark.

Las capturas permiten verificar:

- Los mensajes ClientHello y ServerHello.
- La versión TLS negociada.
- El establecimiento de nuevas conexiones TCP.
- La reutilización de conexiones HTTP.
- La ejecución aislada del handshake.

## 16. Alcance y limitaciones

El experimento se desarrolla en un entorno controlado, utilizando una única máquina virtual, comunicación mediante loopback y un endpoint HTTP con una carga útil mínima.

Los resultados pueden verse afectados por la planificación del sistema operativo, la virtualización, las implementaciones criptográficas y la variabilidad de los temporizadores.

Por lo tanto, las conclusiones se limitan al entorno experimental estudiado y no deben extrapolarse directamente a todos los sistemas distribuidos o microservicios en producción.

## 17. Referencias técnicas

- RFC 5246 — The Transport Layer Security (TLS) Protocol Version 1.2.
- RFC 8446 — The Transport Layer Security (TLS) Protocol Version 1.3.
- Documentación oficial de Microsoft .NET.
- Documentación de OpenSSL.
- Manual de tc-netem.
- Documentación de Wireshark.
- Documentación de Oracle VirtualBox.