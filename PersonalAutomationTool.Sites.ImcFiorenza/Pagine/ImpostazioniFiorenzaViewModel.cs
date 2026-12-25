using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Componenti;
using PersonalAutomationTool.Sites.ImcFiorenza.Condivisi;
using PersonalAutomationTool.Sites.ImcFiorenza.Dati;
using PersonalAutomationTool.Sites.ImcFiorenza.TimbroFirma;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// La sezione di IMC Fiorenza nelle Impostazioni: dov'è il suo database, a che versione è e quante righe ha, oppure
    /// perché non è disponibile. Lo stato si legge all'attivazione del sito e di nuovo dopo una modifica in
    /// Sviluppo › Database o da SharePoint (<see cref="Aggiorna"/>). Dal thread UI.
    /// </summary>
    public sealed class ImpostazioniFiorenzaViewModel : ViewModelBase
    {
        private readonly string _cartellaSito;
        private readonly Func<string, bool> _apriCartella;

        /// <param name="cartellaSito">La cartella di IMC Fiorenza, aperta da «Apri la cartella».</param>
        /// <param name="percorsoDatabase">Il file del database, mostrato anche quando non è disponibile.</param>
        /// <param name="stato">Lo stato letto all'attivazione; null se il database non è disponibile.</param>
        /// <param name="errore">Perché il database non è disponibile; null se lo è.</param>
        public ImpostazioniFiorenzaViewModel(string cartellaSito, string percorsoDatabase, StatoDatabaseFiorenza? stato, string? errore)
            : this(cartellaSito, percorsoDatabase, stato, errore, _ => false)
        {
            _apriCartella = ApriInEsplora;
        }

        /// <summary>Il log del sito.</summary>
        internal Action<string, Exception?>? Anomalia { get; init; }

        /// <param name="apriCartella">Apre una cartella e dice se c'è riuscito; i test ne passano uno finto.</param>
        internal ImpostazioniFiorenzaViewModel(string cartellaSito, string percorsoDatabase, StatoDatabaseFiorenza? stato, string? errore,
                                               Func<string, bool> apriCartella)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cartellaSito);
            ArgumentException.ThrowIfNullOrWhiteSpace(percorsoDatabase);
            if ((stato is null) == (errore is null))
                throw new ArgumentException("Serve lo stato del database oppure il motivo per cui non è disponibile, non entrambi.");

            _cartellaSito = cartellaSito;
            _apriCartella = apriCartella ?? throw new ArgumentNullException(nameof(apriCartella));
            PercorsoDatabase = percorsoDatabase;
            _stato = stato;
            Errore = errore;
            ApriCartellaCommand = new RelayCommand(_ => ApriCartella());
        }

        /// <summary>Il file del database.</summary>
        public string PercorsoDatabase { get; }

        /// <summary>Da dove vengono treni e mail; null se la sezione non lo mostra.</summary>
        public StatoDatiCondivisi? Condivisi { get; init; }

        /// <summary>La cartella di lavoro del cantiere; null se la sezione non la mostra.</summary>
        public CartellaWorkViewModel? Work { get; init; }

        /// <summary>CID e firma per i documenti; null se la sezione non li mostra.</summary>
        public TimbroFirmaViewModel? TimbroFirma { get; init; }

        /// <summary>I cataloghi dei componenti, uno per famiglia di treni; null se la sezione non li mostra.</summary>
        public CataloghiViewModel? Cataloghi { get; init; }

        private StatoDatabaseFiorenza? _stato;
        /// <summary>L'ultimo stato letto; null se il database non è disponibile.</summary>
        public StatoDatabaseFiorenza? Stato
        {
            get => _stato;
            private set
            {
                if (SetProperty(ref _stato, value)) OnPropertyChanged(nameof(Riepilogo));
            }
        }

        /// <summary>Il database c'è ed è alla versione di questa applicazione.</summary>
        public bool Pronto => Stato is not null;

        /// <summary>Perché il database non è disponibile, da mostrare così com'è; null se è pronto.</summary>
        public string? Errore { get; }

        /// <summary>Es. <c>Schema alla versione 1 · nessuna flotta · nessun treno · rubrica vuota</c>; vuoto se non è pronto.</summary>
        public string Riepilogo => Stato is null ? string.Empty : DescriviStato(Stato);

        /// <summary>«Apri la cartella»: la cartella di IMC Fiorenza in Esplora file.</summary>
        public ICommand ApriCartellaCommand { get; }

        private string? _avvisoCartella;
        /// <summary>Mostrato sotto il pulsante se la cartella non si è aperta.</summary>
        public string? AvvisoCartella
        {
            get => _avvisoCartella;
            private set => SetProperty(ref _avvisoCartella, value);
        }

        /// <summary>Il riepilogo dello stato, con singolari e plurali giusti. Funzione pura, per i test.</summary>
        internal static string DescriviStato(StatoDatabaseFiorenza stato)
        {
            ArgumentNullException.ThrowIfNull(stato);
            string flotte = stato.Flotte switch { 0 => "nessuna flotta", 1 => "1 flotta", var n => $"{n} flotte" };
            string treni = stato.Treni switch { 0 => "nessun treno", 1 => "1 treno", var n => $"{n} treni" };
            string rubrica = stato.IndirizziEmail switch { 0 => "rubrica vuota", 1 => "1 indirizzo in rubrica", var n => $"{n} indirizzi in rubrica" };
            return $"Schema alla versione {stato.Versione} · {flotte} · {treni} · {rubrica}";
        }

        /// <summary>Le righe del database sono cambiate. Solo per un database già pronto.</summary>
        internal void Aggiorna(StatoDatabaseFiorenza stato)
        {
            ArgumentNullException.ThrowIfNull(stato);
            if (Pronto) Stato = stato;
        }

        private void ApriCartella()
        {
            AvvisoCartella = _apriCartella(_cartellaSito)
                ? null
                : $"La cartella di IMC Fiorenza non si è aperta. Si trova in {_cartellaSito}";
        }

        private bool ApriInEsplora(string cartella)
        {
            try
            {
                Directory.CreateDirectory(cartella);
                using var processo = Process.Start(new ProcessStartInfo(cartella) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Anomalia?.Invoke($"IMC Fiorenza: cartella non aperta ({cartella})", ex);
                return false;
            }
        }
    }
}
