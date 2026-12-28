using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Condivisi
{
    /// <summary>Come si mostra l'origine dei treni o delle mail: lo stesso testo in barra di stato e nelle pagine di Sviluppo.</summary>
    public sealed class IndicatoreOrigine : ViewModelBase
    {
        private const int VociElencate = 6;
        private readonly string _nome;
        private readonly Func<DateTime> _adesso;
        private StatoFonte _stato = StatoFonte.Iniziale;

        internal IndicatoreOrigine(string nome, Func<DateTime> adesso)
        {
            (_nome, _adesso) = (nome, adesso);
            Voce = new VoceBarraStato(ChiaviShell.Impostazioni, string.Empty, LivelloStato.Spento);
            Applica(StatoFonte.Iniziale);
        }

        /// <summary>La voce nella barra di stato: porta alle Impostazioni, dove si ricarica. Testo e colore valgono anche per le pagine.</summary>
        public VoceBarraStato Voce { get; }

        private string _spiegazione = string.Empty;
        /// <summary>Il motivo del ripiego, o quando SharePoint è stato letto l'ultima volta.</summary>
        public string Spiegazione { get => _spiegazione; private set => SetProperty(ref _spiegazione, value); }

        private string _modificheLocali = string.Empty;
        /// <summary>Le voci modificate su questo PC e diverse da SharePoint; vuoto se nessuna.</summary>
        public string ModificheLocali
        {
            get => _modificheLocali;
            private set { if (SetProperty(ref _modificheLocali, value)) OnPropertyChanged(nameof(HaModificheLocali)); }
        }

        public bool HaModificheLocali => ModificheLocali.Length > 0;

        private string _daControllare = string.Empty;
        /// <summary>Le voci valide ma strane, con il perché; vuoto se nessuna.</summary>
        public string DaControllare
        {
            get => _daControllare;
            private set { if (SetProperty(ref _daControllare, value)) OnPropertyChanged(nameof(HaDaControllare)); }
        }

        public bool HaDaControllare => DaControllare.Length > 0;

        /// <summary>Lo stesso stato detto adesso: un'ora di ieri ha bisogno del giorno.</summary>
        internal void Rinfresca() => Applica(_stato);

        internal void Applica(StatoFonte stato)
        {
            _stato = stato;
            string? quando = Quando(stato.AggiornataAlle);
            (Voce.Testo, Voce.Livello, Spiegazione) = stato.Origine switch
            {
                OrigineDati.SharePoint => ($"{_nome}: SharePoint (aggiornato {quando})", LivelloStato.Ok,
                    "Dati della cartella condivisa: un file nuovo arriva da solo."),
                OrigineDati.MemoriaLocale => (
                    $"{_nome}: Memoria locale ({(stato.FileAssente ? "su SharePoint non c'è ancora il file" : stato.FileRaggiunto ? "file di SharePoint non utilizzabile" : "SharePoint non raggiungibile")})",
                    LivelloStato.Attenzione,
                    $"Motivo: {stato.Motivo}. Si usano gli ultimi dati presenti su questo PC" +
                    (quando is null ? "." : $". Ultima lettura di SharePoint: {quando}.")),
                OrigineDati.NonDisponibile => ($"{_nome}: non disponibili", LivelloStato.Errore,
                    "Il database di IMC Fiorenza non è disponibile: il motivo è nelle Impostazioni."),
                _ => ($"{_nome}: Memoria locale (lettura di SharePoint in corso)", LivelloStato.Spento,
                    "Si usano i dati presenti su questo PC finché la lettura non finisce."),
            };

            var strane = stato.DaControllare ?? [];
            if (strane.Count > 0) Voce.Testo += $" · {strane.Count} da controllare";
            DaControllare = strane.Count == 0 ? string.Empty : $"Da controllare: {Elenco(strane, "; ")}";
            ModificheLocali = Descrivi(stato);
            Voce.Suggerimento = string.Join('\n', new[] { Spiegazione, ModificheLocali, DaControllare }.Where(t => t.Length > 0));
        }

        /// <summary>L'ora se è di oggi, altrimenti anche il giorno.</summary>
        private string? Quando(DateTime? lettura)
        {
            DateTime oggi = _adesso().Date;
            return lettura?.ToString(lettura.Value.Date == oggi ? "HH:mm" : lettura.Value.Year == oggi.Year ? "dd/MM HH:mm" : "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        }

        private static string Elenco(IReadOnlyList<string> voci, string separatore) =>
            string.Join(separatore, voci.Take(VociElencate)) + (voci.Count > VociElencate ? $" e altre {voci.Count - VociElencate}" : string.Empty);

        private static string Descrivi(StatoFonte stato)
        {
            int quante = stato.ModificheLocali.Count;
            if (quante == 0) return string.Empty;
            string elenco = Elenco(stato.ModificheLocali, ", ");
            return quante == 1
                ? $"1 modifica locale, diversa da SharePoint e mantenuta: {elenco}"
                : $"{quante} modifiche locali, diverse da SharePoint e mantenute: {elenco}";
        }
    }

    /// <summary>
    /// Ciò che l'interfaccia di Fiorenza sa dei dati condivisi: l'origine di treni e mail, «Ricarica da SharePoint» e «Usa la
    /// versione di SharePoint». Uno per attivazione, del modulo, che lo aggiorna a ogni <see cref="OrigineDatiCambiata"/>.
    /// Dal thread UI.
    /// </summary>
    public sealed class StatoDatiCondivisi : ViewModelBase
    {
        private readonly Func<SincronizzazioneSharePoint?> _sincronizzazione;
        private readonly Func<string, bool> _conferma;

        /// <param name="sincronizzazione">Quella dell'attivazione in corso; null se non è ancora partita o è già ferma.</param>
        /// <param name="conferma">Chiede all'utente prima di buttare le modifiche locali; null per la finestra di dialogo.</param>
        /// <param name="adesso">L'orologio; null per quello vero.</param>
        internal StatoDatiCondivisi(Func<SincronizzazioneSharePoint?> sincronizzazione, Func<string, bool>? conferma = null, Func<DateTime>? adesso = null)
        {
            adesso ??= () => DateTime.Now;
            (Treni, Mail, Destinatari, Consegna, Strumenti) = (new("Treni", adesso), new("Mail", adesso), new("Destinatari", adesso), new("Destinatari", adesso), new("Strumenti", adesso));
            _sincronizzazione = sincronizzazione ?? throw new ArgumentNullException(nameof(sincronizzazione));
            _conferma = conferma ?? ChiediConferma;
            RicaricaCommand = new RelayCommand(_ => Avvia(s => s.RicaricaAsync()), _ => !LetturaInCorso);
            UsaSharePointTreniCommand = new RelayCommand(_ => Sostituisci(Treni, s => s.UsaSharePointAsync(treni: true)), _ => Sostituibile(Treni));
            UsaSharePointMailCommand = new RelayCommand(_ => Sostituisci(Mail, s => s.UsaSharePointAsync(treni: false)), _ => Sostituibile(Mail));
            UsaSharePointStrumentiCommand = new RelayCommand(_ => Sostituisci(Strumenti, s => s.UsaSharePointStrumentiAsync()), _ => Sostituibile(Strumenti));
        }

        public IndicatoreOrigine Treni { get; }

        public IndicatoreOrigine Mail { get; }

        /// <summary>Chi riceve le mail «DDC &amp; Report»: si vede solo in Sviluppo › Destinatari mail.</summary>
        public IndicatoreOrigine Destinatari { get; }

        /// <summary>Chi riceve le mail «Consegna materiale»: si vede in Sviluppo › Destinatari mail e nella pagina che le prepara.</summary>
        public IndicatoreOrigine Consegna { get; }

        /// <summary>Gli strumenti di misura: si vede anche in Sviluppo › Strumentazioni.</summary>
        public IndicatoreOrigine Strumenti { get; }

        private bool _letturaInCorso;
        public bool LetturaInCorso
        {
            get => _letturaInCorso;
            private set => SetProperty(ref _letturaInCorso, value);
        }

        public ICommand RicaricaCommand { get; }
        public ICommand UsaSharePointTreniCommand { get; }
        public ICommand UsaSharePointMailCommand { get; }
        public ICommand UsaSharePointStrumentiCommand { get; }

        internal void Applica(OrigineDatiCambiata evento)
        {
            Treni.Applica(evento.Treni);
            Mail.Applica(evento.Mail);
            if (evento.Destinatari is { } destinatari) Destinatari.Applica(destinatari);
            if (evento.Consegna is { } consegna) Consegna.Applica(consegna);
            if (evento.Strumenti is { } strumenti) Strumenti.Applica(strumenti);
            LetturaInCorso = evento.LetturaInCorso;
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>La finestra è tornata in vista, magari il giorno dopo.</summary>
        internal void Rinfresca()
        {
            foreach (var indicatore in new[] { Treni, Mail, Destinatari, Consegna, Strumenti }) indicatore.Rinfresca();
        }

        /// <summary>Senza modifiche locali il collegamento non si vede: attivo, con Tab ci si finirebbe sopra lo stesso.</summary>
        private bool Sostituibile(IndicatoreOrigine indicatore) => indicatore.HaModificheLocali && !LetturaInCorso;

        private void Sostituisci(IndicatoreOrigine indicatore, Func<SincronizzazioneSharePoint, Task> lavoro)
        {
            if (_conferma($"{indicatore.ModificheLocali}.\n\nSostituirle con la versione di SharePoint? Le modifiche fatte su questo PC andranno perse."))
                Avvia(lavoro);
        }

        private void Avvia(Func<SincronizzazioneSharePoint, Task> lavoro)
        {
            // Non lancia: gli errori finiscono nello stato e nel log.
            if (_sincronizzazione() is { } sincronizzazione) _ = lavoro(sincronizzazione);
        }

        private static bool ChiediConferma(string testo) =>
            MessageBox.Show(testo, "Usa la versione di SharePoint", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
