using System.Text.Json.Nodes;
using StudySpace.Servicios;

namespace StudySpace.Vistas;

public partial class PaginaPiloto : ContentPage
{
    private readonly ServicioPiloto _piloto;
    private string _participante = "";
    private string _versionConsentimiento = "";
    private bool _ocupado;
    private int _estrellas;
    private Button[] Estrellas => new[] { Estrella1, Estrella2, Estrella3, Estrella4, Estrella5 };

    public PaginaPiloto(ServicioPiloto piloto)
    {
        InitializeComponent();
        _piloto = piloto;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ActualizarAsync();
    }

    private static string Texto(JsonObject n, string k) => n[k]?.GetValue<string>() ?? "";
    private static bool Bool(JsonObject n, string k) => n[k]?.GetValue<bool>() ?? false;

    private void Ocupado(bool v)
    {
        _ocupado = v;
        Cargando.IsVisible = Cargando.IsRunning = v;
        ActualizarButton.IsEnabled = InscribirButton.IsEnabled = EnviarButton.IsEnabled = RetirarButton.IsEnabled = !v;
        CodigoEntry.IsEnabled = ConsentimientoCheck.IsEnabled = ComentarioEditor.IsEnabled = !v;
        foreach (var b in Estrellas) b.IsEnabled = !v;
    }

    private void Mensaje(string s)
    {
        MensajeLabel.Text = s;
        MensajeLabel.IsVisible = s.Length > 0;
    }

    private string Error(Exception ex) => ex is InvalidOperationException ? ex.Message : "No se pudo conectar. Comprueba tu conexión e inténtalo nuevamente.";

    private async Task AvisoAsync(string titulo, string texto)
    {
        Mensaje(texto);
        await DisplayAlert(titulo, texto, "Entendido");
    }

    private void OnDetalles(object? sender, EventArgs e)
    {
        DetallesPanel.IsVisible = !DetallesPanel.IsVisible;
        DetallesButton.Text = DetallesPanel.IsVisible ? "Ocultar información completa" : "Ver información completa de privacidad";
    }

    private void Aplicar(JsonObject n)
    {
        string estado = Texto(n, "participacion");
        _participante = Texto(n, "participante");
        _versionConsentimiento = Texto(n, "consentimiento_version");
        bool inscrito = estado == "activa" || estado == "finalizada";
        bool puedeEvaluar = Bool(n, "puede_evaluar") && inscrito;
        GuiaPanel.IsVisible = estado == "no_inscrito";
        PrivacidadPanel.IsVisible = true;
        InscripcionPanel.IsVisible = estado == "no_inscrito";
        EvaluacionPanel.IsVisible = puedeEvaluar;
        RetiradaPanel.IsVisible = RetirarButton.IsVisible = inscrito;
        EstadoLabel.Text = estado switch
        {
            "no_inscrito" => "Todavía no participas",
            "activa" => "Prueba en curso · registro activo",
            "finalizada" => "¡Completaste tus 7 días!",
            "retirada" => "Participación retirada",
            _ => "Estado no disponible"
        };
        SiguienteLabel.Text = estado switch
        {
            "no_inscrito" => "Revisa las instrucciones y las condiciones. Si estás de acuerdo, introduce tu código de invitación para comenzar.",
            "activa" => "Usa Study Space normalmente. Los registros se envían automáticamente cuando sea posible. Puedes dejar tu opinión cuando quieras.",
            "finalizada" when puedeEvaluar => "Ya no se registran nuevas acciones. Si tienes registros pendientes, sincronízalos cuanto antes. Envía o actualiza tu opinión en el formulario de abajo.",
            "finalizada" => "Terminó también el plazo de evaluación. Gracias por participar; puedes seguir usando Study Space normalmente.",
            "retirada" => "Se detuvo el registro y se eliminaron tus eventos y evaluación del piloto. Puedes continuar usando Study Space.",
            _ => "Actualiza el estado para volver a consultar."
        };
        ResponsableLabel.Text = $"Responsable: {Texto(n,"responsable")}\nContacto para derechos y consultas: {Texto(n,"contacto")}";
        ProgresoPanel.IsVisible = false;
        FechasLabel.Text = "";
        if (inscrito && DateTimeOffset.TryParse(Texto(n,"inicio_utc"), out var ini) &&
            DateTimeOffset.TryParse(Texto(n,"fin_utc"), out var fin) && fin > ini)
        {
            // Usar la hora reportada por el servidor, no la fecha de instalación ni el número de aperturas.
            var ahora = DateTimeOffset.TryParse(Texto(n,"servidor_utc"), out var servidor) ? servidor : DateTimeOffset.UtcNow;
            double proporcion = estado == "finalizada" ? 1 : Math.Clamp((ahora - ini).TotalSeconds / (fin - ini).TotalSeconds, 0d, 1d);
            int dia = Math.Clamp((int)Math.Floor(Math.Max(0, (ahora - ini).TotalDays)) + 1, 1, 7);
            ProgresoBar.Progress = proporcion;
            ProgresoLabel.Text = estado == "finalizada" ? "7 de 7 días · período finalizado" : $"Día {dia} de 7 · {Math.Floor(proporcion * 100):0}% del tiempo";
            FechasLabel.Text = $"Inicio: {ini.ToLocalTime():dd/MM/yyyy HH:mm}\nFin: {fin.ToLocalTime():dd/MM/yyyy HH:mm} (hora local)";
            if (puedeEvaluar) FechasLabel.Text += $"\nPuedes evaluar hasta: {fin.AddDays(7).ToLocalTime():dd/MM/yyyy HH:mm}";
            ProgresoPanel.IsVisible = true;
        }
        if (n["evaluacion"] is JsonObject ev && puedeEvaluar)
        {
            Seleccionar(ev["estrellas"]?.GetValue<int>() ?? 0);
            ComentarioEditor.Text = Texto(ev,"comentario");
            EnviarButton.Text = "Actualizar evaluación";
            EvaluacionEstadoLabel.Text = "Ya tienes una evaluación guardada. Si la modificas y envías, reemplazarás tu respuesta anterior.";
        }
        else
        {
            Seleccionar(0);
            ComentarioEditor.Text = "";
            EnviarButton.Text = "Enviar evaluación";
            EvaluacionEstadoLabel.Text = "Aún no has enviado tu evaluación.";
        }
    }

    private async Task ActualizarAsync()
    {
        if (_ocupado) return;
        Ocupado(true);
        Mensaje("");
        try { Aplicar(await _piloto.EstadoAsync()); }
        catch (Exception ex)
        {
            InscripcionPanel.IsVisible = EvaluacionPanel.IsVisible = GuiaPanel.IsVisible = ProgresoPanel.IsVisible = false;
            _participante = _piloto.ParticipanteLocal();
            RetiradaPanel.IsVisible = RetirarButton.IsVisible = _participante.Length > 0;
            EstadoLabel.Text = _piloto.RetiradaPendiente() ? "Registro local detenido. Retirada pendiente de confirmación." : "No pudimos consultar tu participación";
            SiguienteLabel.Text = "Comprueba tu conexión y pulsa Actualizar estado y sincronizar. Puedes seguir utilizando la aplicación.";
            Mensaje(Error(ex));
        }
        finally { Ocupado(false); }
    }

    private async void OnActualizar(object? sender, EventArgs e)
    {
        if (_ocupado) return;
        if (EvaluacionPanel.IsVisible && !await DisplayAlert("Actualizar estado", "Se consultará la última evaluación guardada. Los cambios del formulario que aún no hayas enviado podrían perderse. ¿Continuar?", "Actualizar", "Cancelar")) return;
        await ActualizarAsync();
    }

    private async void OnVolver(object? sender, EventArgs e)
    {
        if (!_ocupado) await Shell.Current.GoToAsync("..");
    }

    private async void OnInscribir(object? sender, EventArgs e)
    {
        if (_ocupado) return;
        if (string.IsNullOrWhiteSpace(CodigoEntry.Text))
        {
            await AvisoAsync("Falta el código de invitación", "Introduce el código que te entregó el equipo de Study Space.");
            CodigoEntry.Focus();
            return;
        }
        if (!ConsentimientoCheck.IsChecked)
        {
            await AvisoAsync("Confirma tu decisión", "Lee las condiciones y marca la casilla solo si tienes 18 años o más y aceptas participar voluntariamente.");
            return;
        }
        Ocupado(true);
        Mensaje("");
        try
        {
            Aplicar(await _piloto.InscribirAsync(CodigoEntry.Text.Trim(), _versionConsentimiento));
            CodigoEntry.Text = "";
            ConsentimientoCheck.IsChecked = false;
            await ContenidoScroll.ScrollToAsync(0, 0, false);
            if (RetiradaPanel.IsVisible && ProgresoBar.Progress < 1)
                await AvisoAsync("¡Tu prueba está en marcha!", "Ya puedes usar Study Space normalmente. No necesitas enviar registros manualmente. Consulta aquí las fechas y deja tu evaluación cuando quieras.");
            else Mensaje("Consulta arriba el estado confirmado por el servidor.");
        }
        catch (Exception ex) { await AvisoAsync("No pudimos iniciar la prueba", Error(ex)); }
        finally { Ocupado(false); }
    }

    private void Seleccionar(int n)
    {
        _estrellas = Math.Clamp(n, 0, 5);
        var botones = Estrellas;
        for (int i = 0; i < botones.Length; i++)
        {
            botones[i].Text = i < _estrellas ? "★" : "☆";
            botones[i].TextColor = i < _estrellas ? Color.FromArgb("#E0A52D") : (Application.Current?.RequestedTheme == AppTheme.Dark ? Color.FromArgb("#C1BBD8") : Color.FromArgb("#626B80"));
        }
        CalificacionLabel.Text = new[] { "Selecciona una calificación", "1 de 5 · Muy mala", "2 de 5 · Mala", "3 de 5 · Regular", "4 de 5 · Buena", "5 de 5 · Excelente" }[_estrellas];
    }

    private void OnEstrella(object? sender, EventArgs e)
    {
        if (!_ocupado && sender is Button b) Seleccionar(Array.IndexOf(Estrellas,b)+1);
    }

    private void OnComentario(object? sender, TextChangedEventArgs e)
    {
        if (ContadorLabel != null) ContadorLabel.Text = $"{e.NewTextValue?.Length ?? 0} / 1000";
    }

    private async void OnEnviar(object? sender, EventArgs e)
    {
        if (_ocupado) return;
        if (_estrellas < 1)
        {
            await AvisoAsync("Elige una calificación", "Selecciona entre 1 y 5 estrellas. Escribir un comentario es opcional.");
            return;
        }
        Ocupado(true);
        Mensaje("");
        try
        {
            await _piloto.EvaluarAsync(_participante, _estrellas, ComentarioEditor.Text?.Trim() ?? "");
            EnviarButton.Text = "Actualizar evaluación";
            EvaluacionEstadoLabel.Text = "Evaluación guardada en el servidor. Puedes actualizarla mientras el plazo siga abierto.";
            await AvisoAsync("Evaluación enviada", "¡Gracias! Tu calificación y tu comentario, si lo escribiste, se guardaron correctamente.");
        }
        catch (Exception ex) { await AvisoAsync("No se pudo confirmar el envío", Error(ex) + " Tu texto sigue en esta pantalla; intenta enviar de nuevo cuando tengas conexión."); }
        finally { Ocupado(false); }
    }

    private async void OnRetirar(object? sender, EventArgs e)
    {
        if (_ocupado || string.IsNullOrEmpty(_participante)) return;
        if (!await DisplayAlert("¿Retirar tu participación?", "Se detendrá el registro local y se solicitará el borrado de tus eventos y evaluación. Si no tienes conexión, quedará pendiente de confirmación. Tu cuenta y tus actividades no se eliminan. ¿Deseas continuar?", "Retirar", "Seguir participando")) return;
        Ocupado(true);
        Mensaje("");
        try
        {
            await _piloto.RetirarAsync(_participante);
            EvaluacionPanel.IsVisible = RetiradaPanel.IsVisible = RetirarButton.IsVisible = ProgresoPanel.IsVisible = false;
            ComentarioEditor.Text = "";
            Seleccionar(0);
            EstadoLabel.Text = "Participación retirada";
            SiguienteLabel.Text = "Se eliminaron tus eventos y evaluación. Puedes continuar utilizando Study Space.";
            await ContenidoScroll.ScrollToAsync(0, 0, false);
            await AvisoAsync("Retirada confirmada", "Tu cuenta, cursos y tareas se mantienen.");
        }
        catch (Exception ex)
        {
            bool pendiente = _piloto.RetiradaPendiente();
            EvaluacionPanel.IsVisible = false;
            ProgresoPanel.IsVisible = false;
            if (pendiente) { ComentarioEditor.Text = ""; Seleccionar(0); }
            EstadoLabel.Text = pendiente ? "Registro local detenido; retirada pendiente de confirmación" : "No se pudo confirmar la retirada";
            SiguienteLabel.Text = "Vuelve a actualizar el estado cuando tengas conexión para comprobar la solicitud.";
            await AvisoAsync("Retirada no confirmada", Error(ex) + " " + SiguienteLabel.Text);
        }
        finally { Ocupado(false); }
    }
}
