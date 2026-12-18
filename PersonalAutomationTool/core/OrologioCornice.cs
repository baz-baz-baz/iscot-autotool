using System;
using System.Globalization;
using System.Windows.Threading;
using PersonalAutomationTool.Core.Eventi;

namespace PersonalAutomationTool.Core
{
    /// <summary>
    /// L'orologio della cornice della finestra (intestazione, turno in corso, pagine che mostrano l'ora): uno solo per
    /// l'applicazione, di nessun cantiere (DESIGN_CANTIERI.md §7.10). Prima l'ora veniva dalla HOME di IMC AV Milano, che
    /// con IMC Fiorenza attiva non deve lavorare.
    ///
    /// <para>
    /// <b>Un risveglio al minuto, e solo in vista.</b> Il timer scatta allo scoccare di ogni minuto (non ogni secondo) e si
    /// ferma quando la finestra è nascosta nell'area di notifica o ridotta a icona (<see cref="VisibilitaApplicazioneCambiata"/>,
    /// §6.1-quinquagies di PROJECT_MEMORY.md); alla ripresa l'ora si aggiorna subito. Da usare dal thread UI.
    /// </para>
    /// </summary>
    public sealed class OrologioCornice : ViewModelBase, IDisposable
    {
        private static readonly CultureInfo Italiano = new("it-IT");

        /// <summary>Margine dopo lo scoccare del minuto: un timer non è mai puntuale al millisecondo, e in anticipo leggerebbe il minuto vecchio.</summary>
        private static readonly TimeSpan Margine = TimeSpan.FromMilliseconds(50);

        private readonly DispatcherTimer _timer;
        private readonly Func<DateTime> _adesso;
        private readonly IDisposable _visibilita;
        private DateTime _minuto;

        /// <param name="adesso">L'ora corrente; nei test un orologio finto.</param>
        public OrologioCornice(EventBus bus, Func<DateTime>? adesso = null)
        {
            ArgumentNullException.ThrowIfNull(bus);
            _adesso = adesso ?? (() => DateTime.Now);

            _timer = new DispatcherTimer(DispatcherPriority.Background);
            _timer.Tick += (_, _) => Scatta();

            _minuto = Tronca(_adesso());
            _visibilita = bus.Sottoscrivi<VisibilitaApplicazioneCambiata>(evento => ImpostaInVista(evento.InVista));
            Programma();
        }

        /// <summary>Data e ora dell'ultimo aggiornamento, al minuto.</summary>
        public DateTime Adesso => _minuto;

        /// <summary>Es. <c>14:05</c>.</summary>
        public string Ora => _minuto.ToString("HH:mm", CultureInfo.InvariantCulture);

        /// <summary>Es. <c>venerdì 18 dicembre</c>.</summary>
        public string Data => _minuto.ToString("dddd d MMMM", Italiano);

        /// <summary>Vero mentre il timer è acceso (finestra in vista).</summary>
        internal bool Acceso => _timer.IsEnabled;

        /// <summary>Rilegge l'ora: se il minuto è cambiato, notifica <see cref="Adesso"/>, <see cref="Ora"/> e, se serve, <see cref="Data"/>.</summary>
        internal void Aggiorna()
        {
            DateTime minuto = Tronca(_adesso());
            if (minuto == _minuto) return;

            bool altroGiorno = minuto.Date != _minuto.Date;
            _minuto = minuto;
            OnPropertyChanged(nameof(Adesso));
            OnPropertyChanged(nameof(Ora));
            if (altroGiorno) OnPropertyChanged(nameof(Data));
        }

        /// <summary>Quanto manca allo scoccare del prossimo minuto, più un piccolo margine. Funzione pura, per i test.</summary>
        internal static TimeSpan AttesaAlProssimoMinuto(DateTime adesso) =>
            TimeSpan.FromMinutes(1) - (adesso - Tronca(adesso)) + Margine;

        internal void ImpostaInVista(bool inVista)
        {
            if (!inVista)
            {
                _timer.Stop();
                return;
            }

            Aggiorna();
            Programma();
        }

        private void Scatta()
        {
            Aggiorna();
            Programma();
        }

        private void Programma()
        {
            _timer.Interval = AttesaAlProssimoMinuto(_adesso());
            _timer.Start();
        }

        private static DateTime Tronca(DateTime ora) => new(ora.Year, ora.Month, ora.Day, ora.Hour, ora.Minute, 0, ora.Kind);

        public void Dispose()
        {
            _timer.Stop();
            _visibilita.Dispose();
        }
    }
}
