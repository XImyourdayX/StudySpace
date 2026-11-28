using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Aplicacion.CasosDeUso;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace StudySpace.Servicios;

// Piloto voluntario: solo nombres de eventos autorizados, fecha UTC y versión.
// Nunca se guardan títulos, descripciones, correos, contraseñas ni tokens en la cola.
public sealed class ServicioPiloto
{
    private readonly HttpClient _http;
    private readonly ServicioAutenticacion _auth;
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly Dictionary<int, DateTimeOffset> _reintentar = new();
    private const string TokenKey = "studyspace_api_php_token";
    private const int LimiteCola = 300;
    public event Action? ActividadActualizada;

    public ServicioPiloto([FromKeyedServices("ApiPHP")] HttpClient http, ServicioAutenticacion auth)
    { _http = http; _auth = auth; }

    private int Usuario => _auth.UsuarioActual?.Id ?? 0;
    private static string Version => $"{AppInfo.Current.VersionString}+{AppInfo.Current.BuildString}";
    private static string Ruta(int id)
    {
#if ANDROID
        // Android no exporta este directorio con Auto Backup. Persiste al reiniciar.
        var raiz = Android.App.Application.Context.NoBackupFilesDir?.AbsolutePath
            ?? FileSystem.CacheDirectory;
#else
        var raiz = FileSystem.CacheDirectory;
#endif
        return Path.Combine(raiz, $"piloto-v1-{id}.json");
    }
    private static string Texto(JsonObject n, string k) => n[k]?.GetValue<string>() ?? "";
    private static bool Bool(JsonObject n, string k) => n[k]?.GetValue<bool>() ?? false;
    private static DateTimeOffset Fecha(JsonObject n, string k) => DateTimeOffset.TryParse(Texto(n,k), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var v) ? v : DateTimeOffset.MinValue;
    private static JsonObject Leer(int id)
    {
        try { return JsonNode.Parse(File.ReadAllText(Ruta(id))) as JsonObject ?? new JsonObject(); }
        catch { return new JsonObject(); }
    }
    private static void Guardar(int id, JsonObject n)
    {
        var ruta = Ruta(id); Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta + ".tmp", n.ToJsonString());
        File.Move(ruta + ".tmp", ruta, true);
    }
    private void VerificarUsuario(int id)
    {
        if (id <= 0 || Usuario != id) throw new InvalidOperationException("Inicia sesión nuevamente.");
    }
    private async Task<(int Codigo, JsonObject Datos)> EnviarAsync(int id, JsonObject cuerpo)
    {
        VerificarUsuario(id);
        var token = await SecureStorage.Default.GetAsync(TokenKey);
        VerificarUsuario(id);
        if (string.IsNullOrWhiteSpace(token) || token.Length != 64 || !token.All(Uri.IsHexDigit))
            throw new InvalidOperationException("Inicia sesión nuevamente.");
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "piloto.php");
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        peticion.Content = new StringContent(cuerpo.ToJsonString(), Encoding.UTF8, "application/json");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var respuesta = await _http.SendAsync(peticion, cts.Token);
        var texto = await respuesta.Content.ReadAsStringAsync(cts.Token);
        VerificarUsuario(id);
        JsonObject datos;
        try { datos = JsonNode.Parse(texto) as JsonObject ?? new JsonObject(); }
        catch { throw new InvalidOperationException("El servicio del piloto no está disponible."); }
        return ((int)respuesta.StatusCode, datos);
    }
    private static JsonObject Correcta((int Codigo, JsonObject Datos) r)
    {
        if (r.Codigo == 200 && Texto(r.Datos,"estado") == "ok") return r.Datos;
        throw new InvalidOperationException(Texto(r.Datos,"estado") switch
        {
            "invitacion_o_consentimiento_invalido" => "Código de invitación incorrecto o consentimiento no confirmado.",
            "inscripciones_cerradas" => "Las inscripciones están cerradas.",
            "sesion_invalida" => "Tu sesión no está activa. Inicia sesión nuevamente.",
            "demasiados_intentos" => "Demasiados intentos. Intenta en unos minutos.",
            "plazo_cerrado" => "El plazo del piloto ha finalizado.",
            "participacion_retirada" => "Tu participación ya fue retirada.",
            "participacion_no_autorizada" => "No hay una participación autorizada para esta cuenta.",
            _ => "No se pudo conectar con el servicio del piloto. Intenta de nuevo."
        });
    }
    private static JsonObject Accion(string a, string participante = "")
    {
        var n = new JsonObject { ["accion"] = a };
        if (participante.Length > 0) n["participante"] = participante;
        return n;
    }
    private static JsonObject AplicarEstado(int uid, JsonObject cache, JsonObject respuesta)
    {
        var p = Texto(respuesta,"participante");
        var estado = Texto(respuesta,"participacion");
        // No persistir comentarios ni datos del responsable en la caché de eventos.
        if (p.Length == 0 || p != Texto(cache,"participante") || estado == "retirada" || estado == "no_inscrito")
            cache = new JsonObject { ["eventos"] = new JsonArray() };
        cache["participante"] = p;
        cache["participacion"] = estado;
        cache["inicio_utc"] = Texto(respuesta,"inicio_utc");
        cache["fin_utc"] = Texto(respuesta,"fin_utc");
        cache["retirada_pendiente"] = false;
        // La invitación puede aparecer al alcanzar el fin, aunque aún no venza al consultar.
        if (estado == "activa") cache["invitacion_revisar"] = true;
        else cache["invitacion_revisar"] = Bool(respuesta,"invitar");
        Guardar(uid,cache);
        return cache;
    }
    private async Task<JsonObject> ActualizarEstadoInternoAsync(int uid)
    {
        VerificarUsuario(uid);
        var cache = Leer(uid);
        if (Bool(cache,"retirada_pendiente"))
        {
            var ret = Correcta(await EnviarAsync(uid,Accion("retirar",Texto(cache,"participante"))));
            cache["participacion"] = Texto(ret,"participacion");
            cache["retirada_pendiente"] = false;
            cache["eventos"] = new JsonArray(); Guardar(uid,cache);
        }
        var r = Correcta(await EnviarAsync(uid,Accion("estado")));
        cache = AplicarEstado(uid,cache,r);
        // Los pendientes se reintentan con cada inicio, reanudación o acción posterior.
        await VaciarColaAsync(uid,cache,true);
        return r;
    }
    public async Task<JsonObject> EstadoAsync()
    {
        var uid = Usuario; VerificarUsuario(uid);
        await _mutex.WaitAsync();
        try { return await ActualizarEstadoInternoAsync(uid); }
        finally { _mutex.Release(); }
    }
    public async Task<JsonObject> InscribirAsync(string codigo, string versionConsentimiento)
    {
        var uid = Usuario; VerificarUsuario(uid);
        await _mutex.WaitAsync();
        try
        {
            VerificarUsuario(uid);
            var req = Accion("inscribir"); req["codigo"] = codigo; req["consentimiento"] = true; req["version_consentimiento"] = versionConsentimiento;
            var r = Correcta(await EnviarAsync(uid,req));
            var cache = AplicarEstado(uid,Leer(uid),r);
            if (Texto(cache,"participacion") == "activa")
            {
                var ahora = DateTimeOffset.UtcNow;
                if (ahora >= Fecha(cache,"inicio_utc") && ahora < Fecha(cache,"fin_utc"))
                {
                    var cola = cache["eventos"] as JsonArray;
                    if (cola == null) { cola = new JsonArray(); cache["eventos"] = cola; }
                    AgregarEvento(cache,cola,"uso_app_diario",ahora); Guardar(uid,cache);
                    await VaciarColaAsync(uid,cache,false);
                }
            }
            return r;
        }
        finally { _mutex.Release(); }
    }
    public async Task EvaluarAsync(string participante, int estrellas, string comentario)
    {
        var uid = Usuario; VerificarUsuario(uid);
        await _mutex.WaitAsync();
        try
        {
            VerificarUsuario(uid);
            var cache = Leer(uid);
            if (Bool(cache,"retirada_pendiente") || Texto(cache,"participante") != participante)
                throw new InvalidOperationException("Actualiza el estado de tu participación.");
            var req = Accion("evaluar",participante); req["estrellas"] = estrellas; req["comentario"] = comentario; req["version_app"] = Version;
            Correcta(await EnviarAsync(uid,req));
        }
        finally { _mutex.Release(); }
    }
    public async Task RetirarAsync(string participante)
    {
        var uid = Usuario; VerificarUsuario(uid);
        await _mutex.WaitAsync();
        try
        {
            VerificarUsuario(uid);
            var cache = Leer(uid);
            if (Texto(cache,"participante") != participante) throw new InvalidOperationException("Actualiza el estado de tu participación.");
            // Detener la captura local y eliminar los pendientes antes de contactar al servidor.
            cache["retirada_pendiente"] = true; cache["eventos"] = new JsonArray(); Guardar(uid,cache);
            Correcta(await EnviarAsync(uid,Accion("retirar",participante)));
            cache["retirada_pendiente"] = false; cache["participacion"] = "retirada";
            cache["invitacion_revisar"] = false; cache["invitacion_lista"] = false; Guardar(uid,cache);
        }
        finally { _mutex.Release(); }
    }
    public bool RetiradaPendiente() { var id=Usuario; return id>0 && Bool(Leer(id),"retirada_pendiente"); }
    public string ParticipanteLocal() { var id=Usuario; return id>0 ? Texto(Leer(id),"participante") : ""; }

    // Normalizar antes de guardar: ninguna navegación individual se transmite.
    private static string? EventoNormalizado(string evento) => evento switch
    {
        "app_apertura" => "uso_app_diario",
        "app_reanudacion" => "uso_app_diario",
        "sesion_inicio" => "uso_app_diario",
        "vista_inicio" => "uso_app_diario",
        "vista_cursos" => "uso_cursos_diario",
        "vista_detalle_curso" => "uso_cursos_diario",
        "vista_detalle_tarea" => "uso_tareas_diario",
        "vista_nueva_tarea" => "uso_tareas_diario",
        "vista_calendario" => "uso_calendario_diario",
        "vista_reportes" => "uso_reportes_diario",
        "uso_app_diario" or "uso_cursos_diario" or "curso_creado" or "curso_eliminado" or "curso_rechazado" or "curso_error" or "uso_tareas_diario" or "tarea_creada" or "tarea_editada" or "tarea_eliminada" or "tarea_completada" or "tarea_reabierta" or "tarea_rechazada" or "tarea_error" or "uso_calendario_diario" or "calendario_tarea_abierta" or "recordatorio_programado" or "recordatorio_pospuesto" or "recordatorio_no_programado" or "recordatorio_no_pospuesto" or "recordatorio_error" or "uso_reportes_diario" or "respaldo_creado" or "respaldo_restaurado" or "respaldo_error" => evento,
        _ => null
    };
    private static bool EsDiario(string evento) => evento.StartsWith("uso_", StringComparison.Ordinal);
    private static string DiaPeru(DateTimeOffset fecha) => fecha.ToOffset(TimeSpan.FromHours(-5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void Registrar(string evento)
    {
        int uid = Usuario;
        var normal = EventoNormalizado(evento);
        if (uid > 0 && normal != null) _ = RegistrarSeguroAsync(uid,normal,DateTimeOffset.UtcNow);
    }
    private static void AgregarEvento(JsonObject cache, JsonArray cola, string evento, DateTimeOffset ocurrido)
    {
        if (EsDiario(evento))
        {
            var dias = cache["dias_registrados"] as JsonObject;
            if (dias == null) { dias = new JsonObject(); cache["dias_registrados"] = dias; }
            var clave = evento + "|" + DiaPeru(ocurrido);
            if (dias.ContainsKey(clave)) return;
            dias[clave] = true;
        }
        while (cola.Count >= LimiteCola) cola.RemoveAt(0);
        cola.Add(new JsonObject { ["id"] = Guid.NewGuid().ToString("N"), ["evento"] = evento,
            ["ocurrido_utc"] = ocurrido.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), ["version_app"] = Version });
    }
    private async Task RegistrarSeguroAsync(int uid, string evento, DateTimeOffset ocurrido)
    {
        await _mutex.WaitAsync();
        try
        {
            if (Usuario != uid) return;
            var cache = Leer(uid);
            if (Fecha(cache,"fin_utc") != DateTimeOffset.MinValue && ocurrido > Fecha(cache,"fin_utc").AddDays(2) && cache["eventos"] is JsonArray vencidos && vencidos.Count > 0)
            { vencidos.Clear(); Guardar(uid,cache); }
            if (Texto(cache,"participacion") != "activa" || Bool(cache,"retirada_pendiente") ||
                ocurrido < Fecha(cache,"inicio_utc") || ocurrido >= Fecha(cache,"fin_utc")) return;
            var cola = cache["eventos"] as JsonArray;
            if (cola == null) { cola = new JsonArray(); cache["eventos"] = cola; }
            AgregarEvento(cache,cola,"uso_app_diario",ocurrido);
            if (evento != "uso_app_diario") AgregarEvento(cache,cola,evento,ocurrido);
            Guardar(uid,cache);
            // Incluso una consulta ya registrada puede reintentar la cola al recuperar conexión.
            await VaciarColaAsync(uid,cache,false);
        }
        catch { /* El seguimiento nunca debe impedir el trabajo académico. */ }
        finally { _mutex.Release(); }
    }
    private async Task VaciarColaAsync(int uid, JsonObject cache, bool forzar)
    {
        if (Bool(cache,"retirada_pendiente") || Texto(cache,"participante").Length == 0) return;
        if (!forzar && _reintentar.TryGetValue(uid,out var siguiente) && siguiente > DateTimeOffset.UtcNow) return;
        if (cache["eventos"] is not JsonArray cola || cola.Count == 0) return;
        if (DateTimeOffset.UtcNow > Fecha(cache,"fin_utc").AddDays(2)) { cola.Clear(); Guardar(uid,cache); return; }
        try
        {
            while (cola.Count > 0 && Usuario == uid)
            {
                int n = Math.Min(50,cola.Count);
                var lote = new JsonArray(); for (int i=0;i<n;i++) lote.Add(cola[i]?.DeepClone());
                var req = Accion("eventos",Texto(cache,"participante")); req["eventos"] = lote;
                var r = await EnviarAsync(uid,req);
                if (r.Codigo == 403 || r.Codigo == 410)
                {
                    cola.Clear(); cache["participacion"] = "finalizada"; Guardar(uid,cache); return;
                }
                Correcta(r);
                // El servidor reconoce duplicados y descarta eventos inválidos/fuera del intervalo.
                for (int i=0;i<n;i++) cola.RemoveAt(0);
                Guardar(uid,cache);
            }
            _reintentar.Remove(uid);
        }
        catch { _reintentar[uid] = DateTimeOffset.UtcNow.AddSeconds(30); }
    }
    // No esperar esta tarea en el flujo de login o de navegación.
    public async Task IniciarActividadAsync(string evento)
    {
        var uid = Usuario; if (uid <= 0) return;
        try { await EstadoAsync(); } catch { }
        if (Usuario != uid) return;
        Registrar(evento);
        MainThread.BeginInvokeOnMainThread(() => ActividadActualizada?.Invoke());
    }
    public async Task<bool> ReclamarInvitacionAsync()
    {
        var uid = Usuario; if (uid <= 0) return false;
        await _mutex.WaitAsync();
        try
        {
            if (Usuario != uid) return false;
            var cache = Leer(uid); var fin=Fecha(cache,"fin_utc");
            if (Bool(cache,"retirada_pendiente") || Texto(cache,"participacion") == "retirada" ||
                fin == DateTimeOffset.MinValue || DateTimeOffset.UtcNow < fin || DateTimeOffset.UtcNow > fin.AddDays(7)) return false;
            if (Bool(cache,"invitacion_lista")) return true;
            if (!Bool(cache,"invitacion_revisar")) return false;
            var r = Correcta(await EnviarAsync(uid,Accion("invitar",Texto(cache,"participante"))));
            cache["invitacion_revisar"] = false;
            cache["invitacion_lista"] = Bool(r,"mostrar"); Guardar(uid,cache);
            return Bool(r,"mostrar");
        }
        catch { return false; }
        finally { _mutex.Release(); }
    }
    public async Task ConfirmarInvitacionLocalAsync(int uid)
    {
        await _mutex.WaitAsync();
        try
        {
            if (Usuario != uid) return;
            var cache=Leer(uid); cache["invitacion_lista"]=false; Guardar(uid,cache);
        }
        catch { }
        finally { _mutex.Release(); }
    }
    // Invocado únicamente tras confirmar la eliminación remota de cuenta (HU17).
    public async Task EliminarCacheLocalAsync(int uid)
    {
        if (uid <= 0) return;
        await _mutex.WaitAsync();
        try
        {
            File.Delete(Ruta(uid)); File.Delete(Ruta(uid)+".tmp");
            _reintentar.Remove(uid);
        }
        finally { _mutex.Release(); }
    }
}
