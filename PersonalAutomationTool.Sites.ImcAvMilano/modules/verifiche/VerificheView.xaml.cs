using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Verifiche
{
    /// <summary>
    /// Vista del modulo VERIFICHE. Oltre a mostrare le tabelle, anima le variazioni segnalate dal
    /// ViewModel (§6.1-quadragies-novies di PROJECT_MEMORY.md): righe nuove in verde che sfuma, righe
    /// rimosse come barra rossa che sparisce in dissolvenza.
    ///
    /// <para>
    /// <b>Le evidenziazioni partono solo quando l'utente le può vedere</b>: scheda VERIFICHE visibile,
    /// finestra non ridotta a icona e attiva. Un aggiornamento arrivato con l'applicazione nascosta
    /// nell'area di notifica, o mentre l'utente lavora in un'altra finestra, resta in attesa nel ViewModel
    /// e si anima nell'istante in cui l'utente torna — tipicamente cliccando sulla notifica. Altrimenti i
    /// 6 secondi si esaurirebbero senza che nessuno li veda.
    /// </para>
    ///
    /// <para>
    /// <b>Stati statici nello XAML, tempo qui.</b> I colori di base vengono dagli stili
    /// (<c>StatoVisivo</c> → verde, rosso, barrato); il code-behind aggiunge solo le due animazioni, con
    /// valori locali sulla riga che tolgono quando finiscono. Tutto sul thread UI: aggiornamenti ravvicinati
    /// non si pestano i piedi perché ogni evidenziazione si conclude solo se la riga ha ancora la
    /// generazione con cui era partita (<see cref="VerificheModel.GenerazioneEvidenziazione"/>).
    /// </para>
    /// </summary>
    public partial class VerificheView : UserControl
    {
        /// <summary>
        /// Verde dell'evidenziazione al suo massimo, più intenso dello stato statico: dal tema (BrushEvidenzaAggiuntaPiena),
        /// così nel tema scuro è un verde scuro sotto il testo chiaro.
        /// </summary>
        private Color VerdePieno => (TryFindResource("BrushEvidenzaAggiuntaPiena") as SolidColorBrush)?.Color ?? Color.FromRgb(0xA5, 0xD6, 0xA7);

        /// <summary>Quanto il verde resta pieno prima di iniziare a sfumare.</summary>
        private static readonly TimeSpan VerdeFisso = TimeSpan.FromSeconds(1.5);

        /// <summary>Durata della dissolvenza finale della barra rossa.</summary>
        private static readonly TimeSpan DissolvenzaRossa = TimeSpan.FromSeconds(1.2);

        /// <summary>
        /// Spazio lasciato sopra la prima riga cambiata quando ci si scorre: l'intestazione della sua
        /// tabella e qualche riga di contesto restano visibili, e le righe cambiate successive (tipicamente
        /// subito sotto) entrano nella stessa schermata.
        /// </summary>
        private const double MargineSopraScorrimento = 160;

        private readonly VerificheViewModel _viewModel;
        private Window? _finestra;
        private bool _scorrimentoRichiesto;

        public VerificheView()
        {
            InitializeComponent();

            _viewModel = VerificheViewModel.Corrente;
            DataContext = _viewModel;

            _viewModel.EvidenziazioniDisponibili += (_, _) => AvviaEvidenziazioniSeVisibili();
            IsVisibleChanged += (_, _) => AvviaEvidenziazioniSeVisibili();
            Loaded += (_, _) =>
            {
                AgganciaFinestra();
                AvviaEvidenziazioniSeVisibili();
            };
        }

        /// <summary>
        /// Chiamata quando l'utente arriva qui da una notifica: evidenzia le variazioni in attesa e scorre
        /// fino alla prima. Se la finestra non è ancora attiva, l'una e l'altra cosa avvengono appena lo diventa.
        /// </summary>
        public void MostraVariazioni()
        {
            _scorrimentoRichiesto = true;
            AvviaEvidenziazioniSeVisibili();
        }

        private void AgganciaFinestra()
        {
            var finestra = Window.GetWindow(this);
            if (ReferenceEquals(finestra, _finestra)) return;

            if (_finestra != null) _finestra.Activated -= OnFinestraAttivata;
            _finestra = finestra;
            if (_finestra != null) _finestra.Activated += OnFinestraAttivata;
        }

        private void OnFinestraAttivata(object? sender, EventArgs e) => AvviaEvidenziazioniSeVisibili();

        private bool UtentePuoVedere =>
            IsVisible && _finestra is { IsActive: true } finestra && finestra.WindowState != WindowState.Minimized;

        private void AvviaEvidenziazioniSeVisibili()
        {
            if (!UtentePuoVedere) return;

            var righe = _viewModel.PrendiEvidenziazioniInSospeso();
            if (righe.Count > 0)
            {
                _ = EseguiEvidenziazioniAsync(righe);
            }
            else if (_scorrimentoRichiesto)
            {
                _ = ScorriAlleVariazioniInCorsoAsync();
            }
        }

        private async Task EseguiEvidenziazioniAsync(IReadOnlyList<VerificheModel> righe)
        {
            try
            {
                var avviate = righe.Select(r => (Riga: r, Generazione: r.GenerazioneEvidenziazione)).ToList();

                // Le righe appena inserite nella collezione non hanno ancora una riga della tabella:
                // la si attende dal layout, che a priorità Loaded è già avvenuto.
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

                foreach (var (riga, generazione) in avviate)
                {
                    if (riga.GenerazioneEvidenziazione == generazione) AnimaRiga(riga);
                }

                if (_scorrimentoRichiesto)
                {
                    _scorrimentoRichiesto = false;
                    ScorriAllaPrima(avviate.Select(a => a.Riga));
                }

                await Task.Delay(VerificheViewModel.DurataEvidenziazione);

                foreach (var (riga, generazione) in avviate)
                {
                    // Un aggiornamento più recente ha già ripreso in carico la riga: è lui a concluderla.
                    if (riga.GenerazioneEvidenziazione != generazione) continue;

                    DataGridRow? rigaTabella = TrovaRigaTabella(riga);
                    _viewModel.ConcludiEvidenziazione(riga, generazione);
                    if (rigaTabella != null)
                    {
                        rigaTabella.ClearValue(BackgroundProperty);
                        rigaTabella.BeginAnimation(OpacityProperty, null);
                    }
                }
            }
            catch (Exception ex)
            {
                AnomalieMilano.Registra("VERIFICHE: evidenziazione delle variazioni non riuscita", ex);
            }
        }

        /// <summary>
        /// Avvia l'animazione di una riga della tabella. Il verde parte pieno, resta così per un momento e
        /// sfuma fino al colore normale della riga (bianco o grigio alternato); la barra rossa resta piena e
        /// si dissolve nell'ultimo secondo, poi il ViewModel la toglie dall'elenco. Una riga senza contenitore
        /// (non dovrebbe capitare: le tabelle non virtualizzano) resta con il solo stato statico.
        /// </summary>
        private void AnimaRiga(VerificheModel riga)
        {
            DataGridRow? rigaTabella = TrovaRigaTabella(riga);
            if (rigaTabella == null) return;

            TimeSpan durata = VerificheViewModel.DurataEvidenziazione;

            if (riga.StatoVisivo == StatoVisivoVerifica.Aggiunta)
            {
                Color normale = ColoreNormaleDi(rigaTabella);
                var pennello = new SolidColorBrush(VerdePieno);
                rigaTabella.Background = pennello;

                var sfumatura = new ColorAnimationUsingKeyFrames { Duration = durata };
                sfumatura.KeyFrames.Add(new DiscreteColorKeyFrame(VerdePieno, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                sfumatura.KeyFrames.Add(new LinearColorKeyFrame(VerdePieno, KeyTime.FromTimeSpan(VerdeFisso)));
                sfumatura.KeyFrames.Add(new LinearColorKeyFrame(normale, KeyTime.FromTimeSpan(durata)));
                pennello.BeginAnimation(SolidColorBrush.ColorProperty, sfumatura);
            }
            else if (riga.StatoVisivo == StatoVisivoVerifica.Rimossa)
            {
                var dissolvenza = new DoubleAnimationUsingKeyFrames { Duration = durata };
                dissolvenza.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                dissolvenza.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(durata - DissolvenzaRossa)));
                dissolvenza.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(durata)));
                rigaTabella.BeginAnimation(OpacityProperty, dissolvenza);
            }
        }

        /// <summary>Il colore che la riga avrebbe senza evidenziazione, per sfumare il verde verso quello e non verso il bianco.</summary>
        private static Color ColoreNormaleDi(DataGridRow rigaTabella)
        {
            if (ItemsControl.ItemsControlFromItemContainer(rigaTabella) is DataGrid tabella)
            {
                Brush? sfondo = ItemsControl.GetAlternationIndex(rigaTabella) % 2 == 1
                    ? tabella.AlternatingRowBackground
                    : tabella.RowBackground;

                if (sfondo is SolidColorBrush tinta) return tinta.Color;
            }

            return Colors.White;
        }

        private DataGridRow? TrovaRigaTabella(VerificheModel riga) =>
            (Griglia500.ItemContainerGenerator.ContainerFromItem(riga)
             ?? Griglia700.ItemContainerGenerator.ContainerFromItem(riga)
             ?? Griglia1000.ItemContainerGenerator.ContainerFromItem(riga)) as DataGridRow;

        /// <summary>
        /// Scorre la pagina fino a portare in alto la prima delle righe indicate, nell'ordine in cui
        /// compaiono a video (ETR500, poi ETR700, poi ETR1000, e dall'alto in basso). Non il minimo
        /// indispensabile a renderla visibile (<c>BringIntoView</c>), che la lascerebbe sul bordo inferiore
        /// con le righe cambiate successive fuori schermo.
        /// </summary>
        private void ScorriAllaPrima(IEnumerable<VerificheModel> righe)
        {
            var insieme = righe.ToHashSet(ReferenceEqualityComparer.Instance);
            if (insieme.Count == 0) return;

            foreach (DataGrid tabella in new[] { Griglia500, Griglia700, Griglia1000 })
            {
                foreach (object elemento in tabella.Items)
                {
                    if (elemento is not VerificheModel verifica || !insieme.Contains(verifica)) continue;

                    FrameworkElement destinazione =
                        tabella.ItemContainerGenerator.ContainerFromItem(elemento) as DataGridRow ?? (FrameworkElement)tabella;

                    // Posizione rispetto alla parte visibile della pagina, più quanto è già scorso: la
                    // posizione nel contenuto, indipendente dallo scorrimento attuale.
                    double posizione = destinazione.TranslatePoint(new Point(0, 0), Scorrimento).Y + Scorrimento.VerticalOffset;
                    Scorrimento.ScrollToVerticalOffset(Math.Max(0, posizione - MargineSopraScorrimento));
                    return;
                }
            }
        }

        /// <summary>
        /// Arrivo da una notifica quando le evidenziazioni sono già partite (l'utente stava già guardando):
        /// scorre comunque fino a quelle ancora in corso, se ce ne sono.
        /// </summary>
        private async Task ScorriAlleVariazioniInCorsoAsync()
        {
            _scorrimentoRichiesto = false;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

            ScorriAllaPrima(_viewModel.VerificheList500
                .Concat(_viewModel.VerificheList700)
                .Concat(_viewModel.VerificheList1000)
                .Where(r => r.StatoVisivo != StatoVisivoVerifica.Normale));
        }
    }
}
