using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>Le finestre di Windows che la scheda apre; i test ne danno di finte.</summary>
    /// <param name="ScegliExcel">I file Excel di uno o più treni; null se si annulla.</param>
    /// <param name="DoveSalvare">Dove mettere il database nuovo, dato il suo nome; null se si annulla.</param>
    internal sealed record DialoghiCataloghi(Func<IReadOnlyList<string>?> ScegliExcel, Func<string, string?> DoveSalvare)
    {
        public static DialoghiCataloghi DiWindows() => new(
            () =>
            {
                var dialogo = new Microsoft.Win32.OpenFileDialog
                {
                    Title = $"I file Excel degli apparati: {string.Join(" e ", Famiglie.Tutte.Select(f => $"«{f.NomeFile()}»"))}, uno o entrambi", Filter = "Cartella di Excel 97-2003 (*.xls)|*.xls", Multiselect = true, CheckFileExists = true,
                };
                return Apri(dialogo) ? dialogo.FileNames : null;
            },
            nome =>
            {
                var dialogo = new Microsoft.Win32.SaveFileDialog { Title = "Il database dei componenti per SharePoint", FileName = nome, DefaultExt = ".db", Filter = "Database (*.db)|*.db", OverwritePrompt = true };
                return Apri(dialogo) ? dialogo.FileName : null;
            });

        private static bool Apri(Microsoft.Win32.CommonDialog dialogo) =>
            (Application.Current?.MainWindow is { } finestra ? dialogo.ShowDialog(finestra) : dialogo.ShowDialog()) == true;
    }

    /// <summary>Il catalogo di una famiglia di treni nelle Impostazioni.</summary>
    /// <param name="Contenuto">Es. «43 apparati».</param>
    public sealed record RigaCatalogo(string Titolo, string Contenuto, bool HaCatalogo);

    /// <summary>
    /// I cataloghi degli apparati nelle Impostazioni: quanti ne hanno, di quando sono e che cosa non va. «Crea da Excel» prepara il database nuovo da
    /// mettere nella cartella condivisa: il programma non scrive mai su SharePoint. Dal thread UI.
    /// </summary>
    public sealed class CataloghiViewModel : ViewModelBase
    {
        private readonly CataloghiComponenti _cataloghi;
        private readonly DialoghiCataloghi _dialoghi;
        private StatoCataloghi _stato;

        internal CataloghiViewModel(CataloghiComponenti cataloghi, DialoghiCataloghi dialoghi)
        {
            (_cataloghi, _dialoghi, _stato) = (cataloghi, dialoghi, cataloghi.Stato);
            RileggiCommand = new RelayCommand(_ => _ = RileggiAsync(), _ => !InCorso);
            CreaCommand = new RelayCommand(_ => _ = CreaAsync(), _ => !InCorso);
        }

        /// <summary>Uno per famiglia di treni, mai insieme.</summary>
        public IReadOnlyList<RigaCatalogo> Righe =>
            [.. Famiglie.Tutte.Select(f => _stato.Cataloghi.GetValueOrDefault(f) is { } c ? new RigaCatalogo($"Catalogo {f.Nome()}", Quanti(c), true) : new RigaCatalogo($"Catalogo {f.Nome()}", "non c'è ancora", false))];

        /// <summary>Da dove vengono, e di quando sono.</summary>
        public string Provenienza => _stato.Provenienza switch
        {
            ProvenienzaCataloghi.SharePoint => $"Dalla cartella SharePoint: «{CartellaCondivisa.NomeComponenti}» del {Data}",
            ProvenienzaCataloghi.CopiaLocale => $"Dalla copia su questo PC: «{CartellaCondivisa.NomeComponenti}» del {Data}",
            _ => $"Arrivano da «{CartellaCondivisa.NomeComponenti}», nella cartella SharePoint del cantiere",
        };

        private string Data => (_stato.ModificatoUtc?.ToLocalTime() ?? default).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        /// <summary>Perché non si usa il database su SharePoint; vuoto se va tutto bene.</summary>
        public string Problema => _stato.Problema ?? string.Empty;
        public bool HaProblema => Problema.Length > 0;

        private string _messaggio = string.Empty;
        /// <summary>Com'è andata l'ultima «Crea da Excel»; vuoto se non la si è usata.</summary>
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        /// <summary>«Rileggi da SharePoint»: anche se sembra uguale.</summary>
        public ICommand RileggiCommand { get; }

        public ICommand CreaCommand { get; }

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
            Applica(_cataloghi.Stato);
        }

        /// <summary>
        /// Dai file Excel al database nuovo. Un treno di cui non si sceglie il file resta com'è adesso: così se ne aggiorna anche uno solo.
        /// </summary>
        internal async Task CreaAsync()
        {
            if (InCorso || _dialoghi.ScegliExcel() is not { Count: > 0 } file) return;
            InCorso = true;
            Di("Leggo i file…", errore: false);
            try
            {
                var letti = await Task.Run(() => file.Select(EstrattoreCatalogo.Leggi).ToList());
                if (letti.GroupBy(c => c.Famiglia).FirstOrDefault(g => g.Count() > 1) is { } doppi) throw new InvalidDataException($"più di un file è del catalogo {doppi.Key.Nome()}: scegline uno");
                var cataloghi = Famiglie.Tutte.Select(f => letti.FirstOrDefault(c => c.Famiglia == f) ?? _cataloghi.Di(f)
                    ?? throw new InvalidDataException($"manca il catalogo {f.Nome()}: scegli anche «{f.NomeFile()}»")).ToList();
                if (_dialoghi.DoveSalvare(CartellaCondivisa.NomeComponenti) is not { } dove)
                {
                    Di(string.Empty, errore: false);
                    return;
                }
                await Task.Run(() => ScritturaAtomica.Scrivi(dove, DatabaseComponenti.Crea(cataloghi)));
                Di(string.Join(Environment.NewLine,
                [
                    $"Creato in {dove}: {string.Join(", ", cataloghi.Select(c => $"{c.Famiglia.Nome()} {Quanti(c)}"))}. Mettilo nella cartella condivisa con il nome «{CartellaCondivisa.NomeComponenti}»: arriverà da solo a tutti.",
                    .. letti.SelectMany(c => c.Avvisi),
                ]), errore: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Di($"Database non creato: {ex.Message}", errore: true);
            }
            finally
            {
                InCorso = false;
            }
        }

        /// <summary>I cataloghi sono cambiati.</summary>
        internal void Applica(StatoCataloghi stato)
        {
            _stato = stato;
            foreach (string proprieta in new[] { nameof(Righe), nameof(Provenienza), nameof(Problema), nameof(HaProblema) }) OnPropertyChanged(proprieta);
        }

        private void Di(string messaggio, bool errore) => (Errore, Messaggio) = (errore, messaggio);

        private static string Quanti(CatalogoComponenti catalogo) => $"{catalogo.Apparati} apparati";
    }
}
