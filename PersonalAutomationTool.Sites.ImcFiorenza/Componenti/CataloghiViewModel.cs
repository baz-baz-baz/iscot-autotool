using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>I due cataloghi degli apparati nelle Impostazioni: quanti ne hanno, da quale file vengono e che cosa non va. Dal thread UI.</summary>
    public sealed class CataloghiViewModel : ViewModelBase
    {
        private readonly CataloghiComponenti _cataloghi;

        /// <param name="scegliFile">Chiede un file Excel, dato il titolo della finestra; null se si annulla.</param>
        internal CataloghiViewModel(CataloghiComponenti cataloghi, Func<string, string?> scegliFile)
        {
            _cataloghi = cataloghi;
            Famiglie = [.. Componenti.Famiglie.Tutte.Select(f => new CatalogoFamigliaViewModel(cataloghi, f, scegliFile))];
            RileggiCommand = new RelayCommand(_ => _ = RileggiAsync(), _ => !InCorso);
        }

        /// <summary>Uno per famiglia di treni, mai insieme.</summary>
        public IReadOnlyList<CatalogoFamigliaViewModel> Famiglie { get; }

        /// <summary>«Rileggi i file»: anche quelli che sembrano uguali.</summary>
        public ICommand RileggiCommand { get; }

        private bool _inCorso;
        public bool InCorso
        {
            get => _inCorso;
            private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        internal async Task RileggiAsync()
        {
            if (InCorso) return;
            InCorso = true;
            try { await _cataloghi.AggiornaAsync(rileggi: true); }
            finally { InCorso = false; }
            foreach (var famiglia in Famiglie) famiglia.Applica(_cataloghi.Stato(famiglia.Famiglia));
        }

        /// <summary>Un catalogo è cambiato.</summary>
        internal void Applica(StatoCatalogo stato) => Famiglie.First(f => f.Famiglia == stato.Famiglia).Applica(stato);

        internal static string? ScegliFileDiWindows(string titolo)
        {
            var dialogo = new Microsoft.Win32.OpenFileDialog { Title = titolo, Filter = "Cartella di Excel 97-2003 (*.xls)|*.xls", CheckFileExists = true };
            return dialogo.ShowDialog() == true ? dialogo.FileName : null;
        }
    }

    /// <summary>Il catalogo di una famiglia di treni nelle Impostazioni.</summary>
    public sealed class CatalogoFamigliaViewModel : ViewModelBase
    {
        private readonly CataloghiComponenti _cataloghi;
        private readonly Func<string, string?> _scegliFile;
        private StatoCatalogo _stato;
        private string? _rifiuto;

        internal CatalogoFamigliaViewModel(CataloghiComponenti cataloghi, FamigliaTreni famiglia, Func<string, string?> scegliFile)
        {
            (_cataloghi, Famiglia, _scegliFile) = (cataloghi, famiglia, scegliFile);
            _stato = cataloghi.Stato(famiglia);
            ScegliCommand = new RelayCommand(_ => _ = ScegliAsync());
            CercaDaSeCommand = new RelayCommand(_ => _ = CercaDaSeAsync());
        }

        internal FamigliaTreni Famiglia { get; }

        public string Titolo => $"Catalogo {Famiglia.Nome()}";

        /// <summary>Es. «43 apparati».</summary>
        public string Contenuto => _stato.Catalogo is { } c ? $"{c.Apparati} apparati" : "Non c'è ancora";
        public bool HaCatalogo => _stato.Catalogo is not null;

        /// <summary>Da quale file viene, e di quando.</summary>
        public string Provenienza => _stato.Catalogo is not { } c
            ? $"Serve il file «{Famiglia.NomeFile()}»: mettilo nella cartella SharePoint del cantiere o in Download, oppure sceglilo qui."
            : $"«{c.Origine.File}» del {c.Origine.ModificatoUtc.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}, " + _stato.Provenienza switch
            {
                ProvenienzaCatalogo.SceltoAMano => "scelto a mano",
                ProvenienzaCatalogo.SharePoint => "dalla cartella SharePoint",
                ProvenienzaCatalogo.Download => "dalla cartella Download",
                _ => $"copia salvata su questo PC il {c.Origine.Letto.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}",
            };

        /// <summary>Perché un file non si è potuto usare; vuoto se va tutto bene.</summary>
        public string Problema => _rifiuto ?? _stato.Problema ?? string.Empty;
        public bool HaProblema => Problema.Length > 0;

        /// <summary>Ciò che nel file è strano, da far correggere a chi lo mantiene.</summary>
        public IReadOnlyList<string> Avvisi => _stato.Catalogo?.Avvisi ?? [];
        public bool HaAvvisi => Avvisi.Count > 0;

        /// <summary>Il file è stato scelto a mano: si può tornare a cercarlo da sé.</summary>
        public bool Scelto => _stato.Scelto is not null;

        public ICommand ScegliCommand { get; }
        public ICommand CercaDaSeCommand { get; }

        internal async Task ScegliAsync()
        {
            if (_scegliFile($"Il file degli apparati {Famiglia.Nome()} («{Famiglia.NomeFile()}»)") is not { } percorso) return;
            string? motivo = await _cataloghi.ScegliAsync(Famiglia, percorso);
            Applica(_cataloghi.Stato(Famiglia));
            _rifiuto = motivo is null ? null : $"File non usato: {motivo}";
            OnPropertyChanged(string.Empty);
        }

        internal async Task CercaDaSeAsync()
        {
            await _cataloghi.TogliSceltaAsync(Famiglia);
            Applica(_cataloghi.Stato(Famiglia));
        }

        internal void Applica(StatoCatalogo stato)
        {
            (_stato, _rifiuto) = (stato, null);
            OnPropertyChanged(string.Empty);
        }
    }
}
