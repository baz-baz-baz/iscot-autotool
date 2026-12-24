using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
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
                    $"{_nome}: Memoria locale ({(stato.FileAssente ? "su SharePoint non c'è ancora il file" : stato.FileRaggiunto ? "file di SharePoint non utilizzabile" : "SharePoint non raggiungibile")})", LivelloStato.Attenzione,
                    $"Motivo: {stato.Motivo}. Si usano gli ultimi dati presenti su questo PC" +
                    (quando is null ? "." : $", letti da SharePoint alle {quando}.")),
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
    /// Ciò che l'interfaccia di Milano sa dei dati condivisi: l'origine di treni e mail, «Ricarica da SharePoint» e «Usa la
    /// versione di SharePoint». Lo aggiorna il modulo del sito a ogni <see cref="OrigineDatiCambiata"/>. Dal thread UI.
    /// </summary>
    public sealed class StatoDatiCondivisi : ViewModelBase
    {
        public static StatoDatiCondivisi Predefinito { get; private set; } = new();

        /// <summary>Alla disattivazione di Milano.</summary>
        internal static void Azzera() => Predefinito = new StatoDatiCondivisi();

        private readonly Func<string, bool> _conferma;

        public StatoDatiCondivisi() : this(ChiediConferma)
        {
        }

        internal StatoDatiCondivisi(Func<string, bool> conferma)
        {
            _conferma = conferma;
            RicaricaCommand = new RelayCommand(_ => Avvia(s => s.RicaricaAsync()), _ => !LetturaInCorso);
            UsaSharePointTreniCommand = new RelayCommand(_ => Sostituisci(Treni, s => s.UsaSharePointAsync(treni: true)), _ => !LetturaInCorso);
            UsaSharePointMailCommand = new RelayCommand(_ => Sostituisci(Mail, s => s.UsaSharePointAsync(treni: false)), _ => !LetturaInCorso);
            UsaSharePointStrumentiCommand = new RelayCommand(_ => Sostituisci(Strumenti, s => s.UsaSharePointStrumentiAsync()), _ => !LetturaInCorso);
        }

        public IndicatoreOrigine Treni { get; } = new("Treni");

        public IndicatoreOrigine Mail { get; } = new("Mail");

        /// <summary>Gli strumenti di misura: si vede in Sviluppo › Strumentazioni.</summary>
        public IndicatoreOrigine Strumenti { get; } = new("Strumenti");

        private bool _letturaInCorso;
        public bool LetturaInCorso
        {
            get => _letturaInCorso;
            private set { if (SetProperty(ref _letturaInCorso, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        public ICommand RicaricaCommand { get; }
        public ICommand UsaSharePointTreniCommand { get; }
        public ICommand UsaSharePointMailCommand { get; }
        public ICommand UsaSharePointStrumentiCommand { get; }

        internal void Applica(OrigineDatiCambiata evento)
        {
            Treni.Applica(evento.Treni);
            Mail.Applica(evento.Mail);
            if (evento.Strumenti is { } strumenti) Strumenti.Applica(strumenti);
            LetturaInCorso = evento.LetturaInCorso;
        }

        private void Sostituisci(IndicatoreOrigine indicatore, Func<SincronizzazioneSharePoint, Task> lavoro)
        {
            if (_conferma($"{indicatore.ModificheLocali}.\n\nSostituirle con la versione di SharePoint? Le modifiche fatte su questo PC andranno perse."))
                Avvia(lavoro);
        }

        private static void Avvia(Func<SincronizzazioneSharePoint, Task> lavoro)
        {
            // Non lancia: gli errori finiscono nello stato e nel log.
            if (SincronizzazioneSharePoint.Corrente is { } sincronizzazione) _ = lavoro(sincronizzazione);
        }

        private static bool ChiediConferma(string testo) =>
            MessageBox.Show(testo, "Usa la versione di SharePoint", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
