using Aplicacion.DTOs;
using StudySpace.VistaModelos;

namespace StudySpace.Vistas;

public partial class PaginaCalendario : ContentPage
{
    private readonly CalendarioVM _vm;
    private readonly StudySpace.Servicios.ServicioPiloto _piloto;

    public PaginaCalendario(CalendarioVM vm, StudySpace.Servicios.ServicioPiloto piloto)
    {
        _vm = vm;
        _piloto = piloto;
        BindingContext = vm;
        InitializeComponent();
    }

    // El calendario interno usa los mismos comandos del ViewModel,
    // evitando enlaces compilados a un antecesor todavia no disponible.
    private void OnDiaTapped(object sender, TappedEventArgs e)
    {
        if (e.Parameter is DiaCalendario dia &&
            _vm.SeleccionarDiaCommand.CanExecute(dia))
        {
            _vm.SeleccionarDiaCommand.Execute(dia);
        }
    }

    private async void OnTareaSeleccionada(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not CollectionView lista ||
            e.CurrentSelection.FirstOrDefault() is not TareaDTO tarea)
            return;

        // Permite volver a abrir la misma tarea al regresar.
        lista.SelectedItem = null;
        if (!_vm.AbrirTareaCommand.CanExecute(tarea))
            return;

        await _vm.AbrirTareaCommand.ExecuteAsync(tarea);
        _piloto.Registrar("calendario_tarea_abierta");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.Cargar();
    }
}
