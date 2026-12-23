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

        internal IndicatoreOrigine(string nome)
        {
            _nome = nome;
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

        internal void Applica(StatoFonte stato)
        {
            string? quando = stato.AggiornataAlle?.ToString("HH:mm", CultureInfo.InvariantCulture);
            (Voce.Testo, Voce.Livello, Spiegazione) = stato.Origine switch
            {
                OrigineDati.SharePoint => ($"{_nome}: SharePoint (aggiornato {quando})", LivelloStato.Ok,
                    "Dati della cartella condivisa: un file nuovo arriva da solo."),
                OrigineDati.MemoriaLocale => (
                    $"{_nome}: Memoria locale ({(stato.FileAssente ? "su SharePoint non c'è ancora il file" : stato.FileRaggiunto ? "file di SharePoint non utilizzabile" : "SharePoint non raggiungibile")})",
                    LivelloStato.Attenzione,
                    $"Motivo: {stato.Motivo}. Si usano gli ultimi dati presenti su questo PC" +
                    (quando is null ? "." : $", letti da SharePoint alle {quando}.")),
                OrigineDati.NonDisponibile => ($"{_nome}: non disponibili", LivelloStato.Errore,
                    "Il database di IMC Fiorenza non è disponibile: il motivo è nelle Impostazioni."),
                _ => ($"{_nome}: Memoria locale (lettura di SharePoint in corso)", LivelloStato.Spento,
                    "Si usano i dati presenti su questo PC finché la lettura non finisce."),
            };

            ModificheLocali = Descrivi(stato);
            Voce.Suggerimento = HaModificheLocali ? $"{Spiegazione}\n{ModificheLocali}" : Spiegazione;
        }

        private static string Descrivi(StatoFonte stato)
        {
            int quante = stato.ModificheLocali.Count;
            if (quante == 0) return string.Empty;
            string elenco = string.Join(", ", stato.ModificheLocali.Take(VociElencate)) + (quante > VociElencate ? $" e altre {quante - VociElencate}" : string.Empty);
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
        internal StatoDatiCondivisi(Func<SincronizzazioneSharePoint?> sincronizzazione, Func<string, bool>? conferma = null)
        {
            _sincronizzazione = sincronizzazione ?? throw new ArgumentNullException(nameof(sincronizzazione));
            _conferma = conferma ?? ChiediConferma;
            RicaricaCommand = new RelayCommand(_ => Avvia(s => s.RicaricaAsync()), _ => !LetturaInCorso);
            UsaSharePointTreniCommand = new RelayCommand(_ => Sostituisci(treni: true), _ => !LetturaInCorso);
            UsaSharePointMailCommand = new RelayCommand(_ => Sostituisci(treni: false), _ => !LetturaInCorso);
        }

        public IndicatoreOrigine Treni { get; } = new("Treni");

        public IndicatoreOrigine Mail { get; } = new("Mail");

        /// <summary>Chi riceve le mail «DDC &amp; Report»: si vede solo in Sviluppo › Destinatari mail.</summary>
        public IndicatoreOrigine Destinatari { get; } = new("Destinatari");

        private bool _letturaInCorso;
        public bool LetturaInCorso
        {
            get => _letturaInCorso;
            private set { if (SetProperty(ref _letturaInCorso, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        public ICommand RicaricaCommand { get; }
        public ICommand UsaSharePointTreniCommand { get; }
        public ICommand UsaSharePointMailCommand { get; }

        internal void Applica(OrigineDatiCambiata evento)
        {
            Treni.Applica(evento.Treni);
            Mail.Applica(evento.Mail);
            if (evento.Destinatari is { } destinatari) Destinatari.Applica(destinatari);
            LetturaInCorso = evento.LetturaInCorso;
        }

        private void Sostituisci(bool treni)
        {
            var indicatore = treni ? Treni : Mail;
            if (_conferma($"{indicatore.ModificheLocali}.\n\nSostituirle con la versione di SharePoint? Le modifiche fatte su questo PC andranno perse."))
                Avvia(s => s.UsaSharePointAsync(treni));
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
