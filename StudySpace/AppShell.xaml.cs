using StudySpace.Vistas;

namespace StudySpace;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute("piloto", typeof(PaginaPiloto));

        // AUTENTICACIÓN
        Routing.RegisterRoute(
            "login",
            typeof(PaginaInicioSesion));

        Routing.RegisterRoute(
            "registro",
            typeof(PaginaRegistro));

        // RECUPERACIÓN DE CONTRASEÑA
        Routing.RegisterRoute(
            "recuperarcontrasena",
            typeof(PaginaRecuperarContrasena));

        // VERIFICACIÓN DE CORREO
        Routing.RegisterRoute(
            "verificarcorreo",
            typeof(PaginaVerificarCorreo));

        // NUEVA TAREA
        Routing.RegisterRoute(
            "nuevatarea",
            typeof(PaginaNuevaTarea));

        // HU12 - DETALLE DE TAREA
        Routing.RegisterRoute(
            "detalletarea",
            typeof(PaginaDetalleTarea));

        // DETALLE DE CURSO
        Routing.RegisterRoute(
            "detallecurso",
            typeof(PaginaDetalleCurso));

        // HU14 - Reportes mensuales (se abre desde Inicio)
        Routing.RegisterRoute(
            "reportes",
            typeof(PaginaReportes));

        // HU16 - Crear y compartir copias cifradas.
        Routing.RegisterRoute(
            "copiasseguridad",
            typeof(PaginaCopiasSeguridad));

        // HU17: conservar la ruta ya existente de Privacidad y mis datos.
        Routing.RegisterRoute(
            "privacidad",
            typeof(PaginaPrivacidadDatos));

        // HU17: lectura de textos legales preliminares.
        Routing.RegisterRoute(
            "documentolegal",
            typeof(PaginaDocumentoLegal));

        // HU17 - Preguntas frecuentes y comentarios para pruebas de campo.
        Routing.RegisterRoute(
            "ayudasoporte",
            typeof(PaginaAyudaSoporte));

        // Premium: pantalla informativa, sin suscripciones ni cobros activos.
        Routing.RegisterRoute(
            "premium",
            typeof(PaginaPremium));
    }
}
