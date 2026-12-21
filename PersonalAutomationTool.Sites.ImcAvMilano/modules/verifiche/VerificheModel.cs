using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.RealtimeImc;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche
{
    /// <summary>
    /// Come una riga della tabella va mostrata in questo momento (§6.1-quadragies-novies di
    /// PROJECT_MEMORY.md). È uno stato <b>di presentazione</b>, temporaneo: dopo pochi secondi ogni riga
    /// torna <see cref="Normale"/>, e le righe <see cref="Rimossa"/> spariscono dall'elenco.
    /// </summary>
    public enum StatoVisivoVerifica
    {
        Normale,

        /// <summary>Appena comparsa nel file Excel: evidenziata in verde.</summary>
        Aggiunta,

        /// <summary>
        /// Non è più nel file: resta a video, nel punto dov'era, come barra rossa con il proprio
        /// contenuto barrato, finché non sparisce in dissolvenza. Non è più un dato: non conta fra le
        /// verifiche e non si può archiviare.
        /// </summary>
        Rimossa,
    }

    /// <summary>
    /// Una verifica letta dal file Excel. Notifica le proprie modifiche perché la stessa istanza resta a
    /// video da un aggiornamento all'altro (il confronto di <c>VerificheDiff</c> la riusa invece di
    /// ricrearla): se una ricarica ne aggiorna il testo o lo stato, la tabella lo mostra senza
    /// ricostruire la riga.
    /// </summary>
    public class VerificheModel : ViewModelBase
    {
        private string _treno = string.Empty;
        private string _loco = string.Empty;
        private string _avaria = string.Empty;
        private StatoVisivoVerifica _statoVisivo;

        public string Treno
        {
            get => _treno;
            set => SetProperty(ref _treno, value ?? string.Empty);
        }

        public string Loco
        {
            get => _loco;
            set => SetProperty(ref _loco, value ?? string.Empty);
        }

        public string Avaria
        {
            get => _avaria;
            set => SetProperty(ref _avaria, value ?? string.Empty);
        }

        /// <summary>Stato di presentazione temporaneo: vedi <see cref="StatoVisivoVerifica"/>.</summary>
        public StatoVisivoVerifica StatoVisivo
        {
            get => _statoVisivo;
            set
            {
                if (!SetProperty(ref _statoVisivo, value)) return;
                OnPropertyChanged(nameof(IsRimossa));
                OnPropertyChanged(nameof(PuoEssereArchiviata));
            }
        }

        /// <summary>Vero per la "barra rossa" di una riga che non è più nel file.</summary>
        public bool IsRimossa => _statoVisivo == StatoVisivoVerifica.Rimossa;

        private PresenzaTreno? _presenzaTabulato;
        /// <summary>
        /// Dove si trova oggi il treno secondo il tabulato REALTIME IMC (colonna TABULATO); <see langword="null"/>
        /// finché il tabulato non è stato letto. Assegnata dal modulo a ogni nuovo tabulato e a ogni nuova lettura
        /// dei file (<see cref="ConfrontoTabulatoVerifiche"/>).
        /// </summary>
        public PresenzaTreno? PresenzaTabulato
        {
            get => _presenzaTabulato;
            set => SetProperty(ref _presenzaTabulato, value);
        }

        /// <summary>
        /// Contatore che cambia a ogni nuova evidenziazione della riga. Chi ha avviato un'evidenziazione
        /// lo memorizza e, allo scadere, la conclude solo se il valore è ancora quello: un aggiornamento
        /// arrivato nel frattempo (la riga appena aggiunta è già stata rimossa, o evidenziata di nuovo)
        /// non viene annullato da un timer vecchio.
        /// </summary>
        internal int GenerazioneEvidenziazione { get; set; }

        /// <summary>
        /// File <c>.xlsx</c> da cui la riga è stata letta. Necessario perché una flotta può essere
        /// alimentata da <b>più cartelle</b> (per "1000" anche ETR1000FH e ETR1000IF, §2.5): senza
        /// questo dato "Verifica Eseguita" non saprebbe quale workbook aggiornare.
        /// </summary>
        public string SourceFilePath { get; set; } = string.Empty;

        /// <summary>
        /// Numero di riga Excel (1-based) da cui la riga proviene, nel foglio principale del file.
        ///
        /// <para>
        /// <b>È l'unico identificatore affidabile della riga.</b> Treno, Loco e Avaria non bastano:
        /// nei file reali esistono righe con stesso treno e stessa loco (ETR1000 31/831 compare due
        /// volte, con richieste diverse). Vale 0 se la riga arriva dal percorso di ripiego ClosedXML,
        /// e in quel caso l'archiviazione viene rifiutata invece di procedere alla cieca.
        /// </para>
        /// </summary>
        public int SourceRowNumber { get; set; }

        /// <summary>
        /// Valore <b>grezzo</b> della colonna TRENO così com'è scritto nel foglio, prima di qualunque
        /// normalizzazione per la visualizzazione.
        ///
        /// <para>
        /// <b>Non coincide sempre con <see cref="Treno"/>, ed è il motivo per cui esiste.</b> Per la
        /// flotta 1000 il ViewModel sostituisce un "ETR1000" generico con il numero di treno reale
        /// risolto dal database tramite la loco (es. il file contiene "ETR1000" e a video compare
        /// "31"). La guardia che, prima di scrivere, verifica che la riga nel file sia ancora quella
        /// selezionata deve confrontare grezzo con grezzo: confrontare il valore mostrato a video con
        /// quello del foglio faceva fallire ogni archiviazione ETR1000 con un falso "la riga non
        /// corrisponde più".
        /// </para>
        /// </summary>
        public string SourceTreno { get; set; } = string.Empty;

        /// <summary>Valore grezzo della colonna LOCO nel foglio. Vedi <see cref="SourceTreno"/>.</summary>
        public string SourceLoco { get; set; } = string.Empty;

        /// <summary>
        /// Identificatore di flotta ("500", "700", "1000") a cui la riga appartiene: seleziona la
        /// configurazione di percorsi e il prefisso del nome file in fase di archiviazione.
        /// </summary>
        public string FleetIdentifier { get; set; } = string.Empty;

        /// <summary>
        /// Vero quando la riga ha tutto ciò che serve per essere archiviata. Le righe lette dal
        /// percorso di ripiego non lo sono: meglio un pulsante che rifiuta con un messaggio chiaro
        /// che un'archiviazione applicata alla riga sbagliata.
        /// </summary>
        public bool PuoEssereArchiviata =>
            !IsRimossa && !string.IsNullOrWhiteSpace(SourceFilePath) && SourceRowNumber > 0;
    }
}
