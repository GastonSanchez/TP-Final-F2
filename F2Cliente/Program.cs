using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using System.Net.Sockets;

// Endpoint del laboratorio
const string Endpoint = "https://localhost:5001/ping";

if (args.Length == 0 || args.Contains("--help"))
{
    PrintUsage();
    return;
}

try
{
    var options = ParseArguments(args);

    var tlsProtocol = options.Tls switch
    {
        "tls12" => SslProtocols.Tls12,
        "tls13" => SslProtocols.Tls13,
        _ => throw new ArgumentException(
            "TLS debe ser tls12 o tls13.")
    };

    Console.WriteLine("=== F2Cliente ===");
    Console.WriteLine($"Endpoint: {Endpoint}");
    Console.WriteLine($"TLS: {options.Tls}");
    Console.WriteLine($"Modo: {options.Mode}");
    Console.WriteLine($"Repeticiones válidas: {options.Repetitions}");
    Console.WriteLine($"RTT registrado: {options.RttMs:F3} ms");
    Console.WriteLine();

    var results = options.Mode switch
    {
        "nueva" => await RunNewConnectionAsync(
            options, tlsProtocol),

        "reutilizada" => await RunReusedConnectionAsync(
            options, tlsProtocol),

        "handshake" => await RunHandshakeAsync(
            options, tlsProtocol),

        _ => throw new NotSupportedException(
            $"El modo '{options.Mode}' todavía no está implementado.")
    };

    int successful = results.Count(r => r.Success);

    // Escritura posterior a todas las mediciones.
    await WriteCsvAsync(options.CsvPath, results);

    Console.WriteLine();
    Console.WriteLine($"Mediciones válidas: {successful}");
    Console.WriteLine($"Errores: {results.Count - successful}");
    Console.WriteLine($"CSV generado: {options.CsvPath}");

    if (successful < options.Repetitions)
    {
        throw new InvalidOperationException(
            "No se alcanzó la cantidad de mediciones válidas solicitadas.");
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"ERROR: {ex.Message}");
    Environment.ExitCode = 1;
}


// ======================================================
// Configuración del handler HTTP y TLS
// ======================================================

static SocketsHttpHandler CreateHandler(SslProtocols protocol)
{
    return new SocketsHttpHandler
    {
        UseProxy = false,
        MaxConnectionsPerServer = 1,

        SslOptions = new SslClientAuthenticationOptions
        {
            EnabledSslProtocols = protocol,
            AllowTlsResume = false
        }
    };
}


static async Task<List<MeasurementResult>> RunNewConnectionAsync(
    ClientOptions options,
    SslProtocols tlsProtocol)
{
    var results = new List<MeasurementResult>();

    // Calentamiento independiente, no registrado.
    using (var warmHandler = CreateHandler(tlsProtocol))
    using (var warmClient = new HttpClient(warmHandler))
    {
        warmClient.Timeout = TimeSpan.FromSeconds(30);

        var warmup = await SendRequestAsync(warmClient);

        if (warmup.Body != "OK")
            throw new InvalidOperationException(
                "Calentamiento fallido.");
    }

    Console.WriteLine("Calentamiento completado.");

    int successful = 0;
    int maxAttempts = options.Repetitions * 2;

    for (int attempt = 1;
         attempt <= maxAttempts &&
         successful < options.Repetitions;
         attempt++)
    {
        try
        {
            // Un handler y cliente nuevos por observación.
            using var handler = CreateHandler(tlsProtocol);
            using var client = new HttpClient(handler);

            client.Timeout = TimeSpan.FromSeconds(30);

            var measurement = await SendRequestAsync(client);

            if (measurement.Body != "OK")
                throw new InvalidOperationException(
                    "Respuesta inesperada.");

            successful++;

            results.Add(new MeasurementResult(
                Guid.NewGuid().ToString("N"),
                options.Tls,
                options.Mode,
                options.RttMs,
                attempt,
                measurement.ElapsedMs,
                null,
                true,
                string.Empty
            ));

            Console.WriteLine(
                $"[{successful}/{options.Repetitions}] " +
                $"{measurement.ElapsedMs:F3} ms");
        }
        catch (Exception ex)
        {
            results.Add(new MeasurementResult(
                Guid.NewGuid().ToString("N"),
                options.Tls,
                options.Mode,
                options.RttMs,
                attempt,
                null,
                null,
                false,
                $"{ex.GetType().Name}: {ex.Message}"
            ));

            Console.WriteLine($"[ERROR] {ex.Message}");
        }
    }

    return results;
}

static async Task<List<MeasurementResult>> RunReusedConnectionAsync(
    ClientOptions options,
    SslProtocols tlsProtocol)
{
    var results = new List<MeasurementResult>();

    // Un único handler y HttpClient para toda la serie.
    using var handler = CreateHandler(tlsProtocol);
    using var client = new HttpClient(handler);

    client.Timeout = TimeSpan.FromSeconds(30);

    // Calentamiento utilizando la misma conexión.
    var warmup = await SendRequestAsync(client);

    if (warmup.Body != "OK")
        throw new InvalidOperationException(
            "El calentamiento no devolvió OK.");

    Console.WriteLine("Calentamiento completado.");
    Console.WriteLine("Comenzando mediciones reutilizadas.");

    for (int repetition = 1;
         repetition <= options.Repetitions;
         repetition++)
    {
        try
        {
            var measurement = await SendRequestAsync(client);

            if (measurement.Body != "OK")
                throw new InvalidOperationException(
                    "Respuesta inesperada.");

            results.Add(new MeasurementResult(
                Guid.NewGuid().ToString("N"),
                options.Tls,
                options.Mode,
                options.RttMs,
                repetition,
                measurement.ElapsedMs,
                null,
                true,
                string.Empty
            ));

            Console.WriteLine(
                $"[{repetition}/{options.Repetitions}] " +
                $"{measurement.ElapsedMs:F3} ms");
        }
        catch (Exception ex)
        {
            results.Add(new MeasurementResult(
                Guid.NewGuid().ToString("N"),
                options.Tls,
                options.Mode,
                options.RttMs,
                repetition,
                null,
                null,
                false,
                $"{ex.GetType().Name}: {ex.Message}"
            ));

            Console.WriteLine(
                $"[ERROR] {ex.Message}");

            // No continuamos la serie: podría establecerse
            // una conexión nueva y alterar el experimento.
            break;
        }
    }

    return results;
}

static async Task<List<MeasurementResult>> RunHandshakeAsync(
    ClientOptions options,
    SslProtocols tlsProtocol)
{
    var results = new List<MeasurementResult>();

    // Calentamiento independiente, no registrado.
    await MeasureHandshakeAsync(tlsProtocol);

    Console.WriteLine("Calentamiento completado.");
    Console.WriteLine("Comenzando mediciones de handshake.");

    int successful = 0;
    int maxAttempts = options.Repetitions * 2;

    for (int attempt = 1;
         attempt <= maxAttempts &&
         successful < options.Repetitions;
         attempt++)
    {
        try
        {
            var measurement =
                await MeasureHandshakeAsync(tlsProtocol);

            successful++;

            results.Add(new MeasurementResult(
                Guid.NewGuid().ToString("N"),
                options.Tls,
                options.Mode,
                options.RttMs,
                attempt,
                null,
                measurement.ElapsedMs,
                true,
                string.Empty
            ));

            Console.WriteLine(
                $"[{successful}/{options.Repetitions}] " +
                $"Handshake {measurement.Protocol}: " +
                $"{measurement.ElapsedMs:F3} ms");
        }
        catch (Exception ex)
        {
            results.Add(new MeasurementResult(
                Guid.NewGuid().ToString("N"),
                options.Tls,
                options.Mode,
                options.RttMs,
                attempt,
                null,
                null,
                false,
                $"{ex.GetType().Name}: {ex.Message}"
            ));

            Console.WriteLine(
                $"[ERROR] Intento {attempt}: {ex.Message}");
        }
    }

    return results;
}

static async Task<(double ElapsedMs, SslProtocols Protocol)>
    MeasureHandshakeAsync(SslProtocols tlsProtocol)
{
    using var tcpClient = new TcpClient();

    using var cancellation =
        new CancellationTokenSource(TimeSpan.FromSeconds(30));

    // La conexión TCP queda fuera de la medición.
    await tcpClient.ConnectAsync(
        "localhost",
        5001,
        cancellation.Token);

    using var ssl = new SslStream(
        tcpClient.GetStream(),
        leaveInnerStreamOpen: false);

    var sslOptions = new SslClientAuthenticationOptions
    {
        TargetHost = "localhost",
        EnabledSslProtocols = tlsProtocol,
        AllowTlsResume = false
    };

    // Medimos únicamente la negociación TLS.
    var stopwatch = Stopwatch.StartNew();

    await ssl.AuthenticateAsClientAsync(
        sslOptions,
        cancellation.Token);

    stopwatch.Stop();

    if (ssl.SslProtocol != tlsProtocol)
    {
        throw new InvalidOperationException(
            $"Protocolo negociado inesperado: {ssl.SslProtocol}");
    }

    return (
        stopwatch.Elapsed.TotalMilliseconds,
        ssl.SslProtocol
    );
}

// ======================================================
// Envío de solicitud y medición
// ======================================================

static async Task<(double ElapsedMs, string Body)>
    SendRequestAsync(HttpClient client)
{
    using var request = new HttpRequestMessage(
        HttpMethod.Get,
        "https://localhost:5001/ping")
    {
        Version = HttpVersion.Version11,
        VersionPolicy = HttpVersionPolicy.RequestVersionExact
    };

    var stopwatch = Stopwatch.StartNew();

    using var response = await client.SendAsync(
        request,
        HttpCompletionOption.ResponseHeadersRead);

    byte[] bodyBytes =
        await response.Content.ReadAsByteArrayAsync();

    stopwatch.Stop();

    response.EnsureSuccessStatusCode();

    string body = Encoding.UTF8.GetString(bodyBytes);

    return (stopwatch.Elapsed.TotalMilliseconds, body.Trim());
}


// ======================================================
// Generación del CSV
// ======================================================

static async Task WriteCsvAsync(
    string path,
    List<MeasurementResult> results)
{
    string? directory = Path.GetDirectoryName(path);

    if (!string.IsNullOrWhiteSpace(directory))
    {
        Directory.CreateDirectory(directory);
    }

    bool writeHeader =
        !File.Exists(path) || new FileInfo(path).Length == 0;

    await using var writer = new StreamWriter(
        path,
        append: true,
        encoding: new UTF8Encoding(false));

    if (writeHeader)
    {
        await writer.WriteLineAsync(
            "id;tls;modo;rtt_ms_medido;repeticion;" +
            "latencia_http_ms;handshake_ms;exito;error");
    }

    foreach (var result in results)
    {
        string line = string.Join(";",
            CsvField(result.Id),
            CsvField(result.Tls),
            CsvField(result.Mode),
            result.RttMs.ToString("F3", CultureInfo.InvariantCulture),
            result.Repetition.ToString(CultureInfo.InvariantCulture),
            result.HttpLatencyMs?.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            result.HandshakeMs?.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            result.Success ? "true" : "false",
            CsvField(result.Error)
        );

        await writer.WriteLineAsync(line);
    }
}

static string CsvField(string? value)
{
    if (string.IsNullOrEmpty(value))
        return string.Empty;

    if (value.Contains(';') ||
        value.Contains('"') ||
        value.Contains('\r') ||
        value.Contains('\n'))
    {
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    return value;
}


// ======================================================
// Lectura y validación de parámetros
// ======================================================

static ClientOptions ParseArguments(string[] args)
{
    var allowed = new HashSet<string>
    {
        "--tls",
        "--modo",
        "--repeticiones",
        "--rtt-ms",
        "--csv"
    };

    if (args.Length % 2 != 0)
    {
        throw new ArgumentException(
            "Cada parámetro debe tener un valor.");
    }

    var values = new Dictionary<string, string>();

    for (int i = 0; i < args.Length; i += 2)
    {
        string key = args[i];

        if (!allowed.Contains(key))
            throw new ArgumentException($"Parámetro desconocido: {key}");

        if (!values.TryAdd(key, args[i + 1]))
            throw new ArgumentException($"Parámetro repetido: {key}");
    }

    string Get(string key)
    {
        if (!values.TryGetValue(key, out string? value) ||
            string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                $"Falta el parámetro obligatorio {key}.");
        }

        return value;
    }

    string tls = Get("--tls").ToLowerInvariant();
    string mode = Get("--modo").ToLowerInvariant();

    if (tls != "tls12" && tls != "tls13")
        throw new ArgumentException("TLS debe ser tls12 o tls13.");

    if (mode != "nueva" &&
        mode != "reutilizada" &&
        mode != "handshake")
    {
        throw new ArgumentException("Modo no reconocido.");
    }

    if (!int.TryParse(Get("--repeticiones"), out int repetitions) ||
        repetitions < 1 ||
        repetitions > 10000)
    {
        throw new ArgumentException(
            "Las repeticiones deben estar entre 1 y 10000.");
    }

    if (!double.TryParse(
        Get("--rtt-ms"),
        NumberStyles.Float,
        CultureInfo.InvariantCulture,
        out double rttMs) ||
        !double.IsFinite(rttMs) ||
        rttMs < 0)
    {
        throw new ArgumentException(
            "El RTT debe ser un número válido mayor o igual a cero. Usá punto decimal.");
    }

    string csvPath = Path.GetFullPath(Get("--csv"));

    return new ClientOptions(
        tls,
        mode,
        repetitions,
        rttMs,
        csvPath
    );
}


// ======================================================
// Ayuda
// ======================================================

static void PrintUsage()
{
    Console.WriteLine(
        """
        F2Cliente - Cliente de medición HTTPS

        Parámetros:
          --tls             tls12 | tls13
          --modo            nueva | reutilizada | handshake
          --repeticiones    Cantidad de mediciones válidas
          --rtt-ms          RTT promedio medido en milisegundos
          --csv             Ruta del archivo CSV

        Ejemplo:
          dotnet run -- --tls tls12 --modo nueva
              --repeticiones 3 --rtt-ms 0
              --csv resultados/prueba.csv
        """
    );
}


// ======================================================
// Modelos
// ======================================================

record ClientOptions(
    string Tls,
    string Mode,
    int Repetitions,
    double RttMs,
    string CsvPath
);

record MeasurementResult(
    string Id,
    string Tls,
    string Mode,
    double RttMs,
    int Repetition,
    double? HttpLatencyMs,
    double? HandshakeMs,
    bool Success,
    string Error
);
