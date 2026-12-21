using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// L'esito dell'ultima verifica dei percorsi Hitachi (<see cref="PathHealthCheckService"/>), per il pallino della voce
    /// Impostazioni nella barra laterale e la riga di stato della card "Percorsi Hitachi" (redesign UI,
    /// §6.1-septuagies-quater di PROJECT_MEMORY.md). La verifica gira da sola una volta poco dopo l'avvio (la lancia
    /// <c>App</c>) e a ogni "Verifica percorsi" dell'utente; sempre in sola lettura, come il servizio.
    ///
    /// <para>Da usare dal thread UI: le proprietà sono legate alla vista.</para>
    /// </summary>
    public sealed class StatoPercorsiHitachi : ViewModelBase
    {
        /// <summary>Lo stato dell'applicazione.</summary>
        public static StatoPercorsiHitachi Predefinito { get; private set; } = new();

        /// <summary>Alla disattivazione di Milano: la prossima attivazione ricontrolla i percorsi da capo.</summary>
        internal static void Azzera() => Predefinito = new StatoPercorsiHitachi();

        private DateTime? _ultimoControllo;
        /// <summary>Quando è finita l'ultima verifica; null se non ce n'è ancora stata una.</summary>
        public DateTime? UltimoControllo
        {
            get => _ultimoControllo;
            private set
            {
                if (!SetProperty(ref _ultimoControllo, value)) return;
                OnPropertyChanged(nameof(Controllato));
                OnPropertyChanged(nameof(Riepilogo));
            }
        }

        public bool Controllato => UltimoControllo is not null;

        private int _errori;
        /// <summary>Percorsi non raggiungibili o senza permessi.</summary>
        public int Errori
        {
            get => _errori;
            private set => SetProperty(ref _errori, value);
        }

        private int _avvisi;
        /// <summary>Percorsi raggiungibili ma con qualcosa da guardare (nessun Excel attivo, file solo nel cloud).</summary>
        public int Avvisi
        {
            get => _avvisi;
            private set => SetProperty(ref _avvisi, value);
        }

        public bool HaProblemi => Errori + Avvisi > 0;

        public bool HaErrori => Errori > 0;

        /// <summary>"Tutti i percorsi sono a posto · controllati alle 08:12", "1 avviso · controllati alle 08:12"…</summary>
        public string Riepilogo => UltimoControllo is { } quando
            ? $"{Descrivi(Errori, Avvisi)} · controllati alle {quando.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : "Non ancora verificati in questa sessione";

        /// <summary>L'esito di una verifica (dell'avvio o dell'utente). Vero se ha trovato problemi che prima non c'erano.</summary>
        public bool Registra(IReadOnlyCollection<PathHealthCheckItem> risultati, DateTime quando)
        {
            bool primaProblemi = HaProblemi;
            Errori = risultati.Count(r => r.Stato is PathHealthStatus.Errore or PathHealthStatus.AccessoNegato);
            Avvisi = risultati.Count(r => r.Stato == PathHealthStatus.Avviso);
            UltimoControllo = quando;
            OnPropertyChanged(nameof(HaProblemi));
            OnPropertyChanged(nameof(HaErrori));
            OnPropertyChanged(nameof(Riepilogo));
            return HaProblemi && !primaProblemi;
        }

        /// <summary>
        /// La verifica fuori dal thread UI (i percorsi SharePoint/OneDrive possono essere lenti), poi <see cref="Registra"/>.
        /// Un errore imprevisto lascia lo stato com'era: il pallino non deve mai inventare un problema, né nasconderne uno
        /// già visto. Vero se ha trovato problemi nuovi.
        /// </summary>
        public async Task<bool> ControllaAsync()
        {
            IReadOnlyList<PathHealthCheckItem> risultati;
            try
            {
                risultati = await Task.Run(PathHealthCheckService.EseguiControllo);
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra("Verifica automatica dei percorsi Hitachi non riuscita", ex);
                return false;
            }
            return Registra(risultati, DateTime.Now);
        }

        internal static string Descrivi(int errori, int avvisi)
        {
            if (errori + avvisi == 0) return "Tutti i percorsi sono a posto";
            string e = errori == 1 ? "1 errore" : $"{errori} errori";
            string a = avvisi == 1 ? "1 avviso" : $"{avvisi} avvisi";
            return errori == 0 ? a : avvisi == 0 ? e : $"{e} e {a}";
        }
    }
}
