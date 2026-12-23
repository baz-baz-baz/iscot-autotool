using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Finestra;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>Un turno di IMC Fiorenza nella Panoramica, acceso quando è quello in corso.</summary>
    public sealed class VoceTurnoFiorenza : ViewModelBase
    {
        internal VoceTurnoFiorenza(TurnoSito turno)
        {
            Turno = turno;
        }

        internal TurnoSito Turno { get; }

        public string Nome => Turno.Nome;

        /// <summary>Es. <c>09:00–18:00</c>.</summary>
        public string Orario => Turno.Orario;

        private bool _inCorso;
        public bool InCorso
        {
            get => _inCorso;
            internal set => SetProperty(ref _inCorso, value);
        }
    }

    /// <summary>
    /// La pagina d'apertura di IMC Fiorenza: LOG &amp; DUMP con la cartella di lavoro, gli interventi aperti, i turni con quello in corso. Non legge
    /// nulla di IMC AV Milano e non ha servizi: l'ora viene da un orologio del modulo, un aggiornamento al minuto.
    /// </summary>
    public sealed class PanoramicaFiorenzaViewModel : ViewModelBase, IDisposable
    {
        private readonly OrologioCornice? _orologio;

        public PanoramicaFiorenzaViewModel(OrologioCornice orologio)
            : this(SitoImcFiorenza.Descrittore, orologio ?? throw new ArgumentNullException(nameof(orologio)))
        {
        }

        /// <param name="orologio">Nullo nei test, che chiamano <see cref="Aggiorna"/> con l'ora che vogliono.</param>
        internal PanoramicaFiorenzaViewModel(SiteDescriptor cantiere, OrologioCornice? orologio)
        {
            Cantiere = cantiere ?? throw new ArgumentNullException(nameof(cantiere));
            Turni = cantiere.Turni.Select(t => new VoceTurnoFiorenza(t)).ToList();
            DescrizioneFuoriTurno = DescriviFuoriTurno(cantiere);

            _orologio = orologio;
            if (_orologio is not null)
            {
                _orologio.PropertyChanged += OnOrologioCambiato;
                Aggiorna(TimeOnly.FromDateTime(_orologio.Adesso));
            }
            else
            {
                Aggiorna(TimeOnly.FromDateTime(DateTime.Now));
            }
        }

        public SiteDescriptor Cantiere { get; }

        /// <summary>La cartella di lavoro; null se la pagina non la mostra.</summary>
        public CartellaWorkViewModel? Work { get; init; }

        /// <summary>«Comprimi LOG e DUMP» e «LOG e DUMP in rete»; null se la pagina non li mostra.</summary>
        public LogDumpViewModel? LogDump { get; init; }

        /// <summary>Gli interventi; null se la pagina non li mostra.</summary>
        public InterventiViewModel? Interventi { get; init; }

        /// <summary>Apre la pagina «Interventi», sull'intervento il cui id è nel parametro.</summary>
        public ICommand? ApriInterventoCommand { get; init; }

        /// <summary>«Nuovo intervento»: apre la pagina che crea le cartelle LOG e DUMP.</summary>
        public ICommand? NuovoInterventoCommand { get; init; }

        public string Etichetta => Cantiere.Nome;

        public IReadOnlyList<VoceTurnoFiorenza> Turni { get; }

        private string _turnoInCorso = string.Empty;
        /// <summary>Es. <c>1° Turno · 09:00–18:00</c>, oppure <c>Fuori turno</c>.</summary>
        public string TurnoInCorso
        {
            get => _turnoInCorso;
            private set
            {
                if (SetProperty(ref _turnoInCorso, value)) OnPropertyChanged(nameof(Sottotitolo));
            }
        }

        private bool _fuoriTurno;
        /// <summary>L'ora attuale non cade in nessun turno di Fiorenza (06:00–09:00 e 18:00–22:00).</summary>
        public bool FuoriTurno
        {
            get => _fuoriTurno;
            private set => SetProperty(ref _fuoriTurno, value);
        }

        /// <summary>Sotto il titolo della pagina, es. <c>Tecnico SSB · 2° Turno · 22:00–06:00</c>.</summary>
        public string Sottotitolo => $"{Cantiere.Ruolo} · {TurnoInCorso}";

        /// <summary>Mostrato fuori turno: quando si è fuori turno, dagli orari del cantiere.</summary>
        public string DescrizioneFuoriTurno { get; }

        /// <summary>
        /// Es. <c>Adesso nessun turno è in corso: si è fuori turno dalle 06:00 alle 09:00 e dalle 18:00 alle 22:00.</c> Gli
        /// intervalli si ricavano dai turni del cantiere, non si scrivono a mano. Funzione pura, per i test.
        /// </summary>
        internal static string DescriviFuoriTurno(SiteDescriptor cantiere)
        {
            var intervalli = IntervalliFuoriTurno(cantiere)
                .Select(i => $"dalle {i.Inizio:HH\\:mm} alle {i.Fine:HH\\:mm}")
                .ToList();
            if (intervalli.Count == 0) return string.Empty;

            string elenco = intervalli.Count == 1
                ? intervalli[0]
                : string.Join(", ", intervalli.Take(intervalli.Count - 1)) + " e " + intervalli[^1];
            return $"Adesso nessun turno è in corso: si è fuori turno {elenco}.";
        }

        /// <summary>Le ore del giorno che nessun turno copre, al minuto, in ordine di inizio (gli intervalli che attraversano la mezzanotte restano interi).</summary>
        internal static IReadOnlyList<(TimeOnly Inizio, TimeOnly Fine)> IntervalliFuoriTurno(SiteDescriptor cantiere)
        {
            const int MinutiAlGiorno = 24 * 60;
            var coperto = new bool[MinutiAlGiorno];
            for (int m = 0; m < MinutiAlGiorno; m++) coperto[m] = cantiere.TurnoAlle(new TimeOnly(m / 60, m % 60)) is not null;

            // Si parte da un minuto coperto e si torna allo stesso: ogni intervallo scoperto si chiude, anche a cavallo della mezzanotte.
            int partenza = Array.IndexOf(coperto, true);
            if (partenza < 0) return [];

            var intervalli = new List<(TimeOnly Inizio, TimeOnly Fine)>();
            int? inizio = null;
            for (int passo = 1; passo <= MinutiAlGiorno; passo++)
            {
                int m = (partenza + passo) % MinutiAlGiorno;
                if (!coperto[m])
                {
                    inizio ??= m;
                }
                else if (inizio is int primo)
                {
                    intervalli.Add((new TimeOnly(primo / 60, primo % 60), new TimeOnly(m / 60, m % 60)));
                    inizio = null;
                }
            }

            return intervalli.OrderBy(i => i.Inizio).ToList();
        }

        /// <summary>Accende il turno che contiene <paramref name="ora"/>; nessuno se è fuori turno.</summary>
        internal void Aggiorna(TimeOnly ora)
        {
            TurnoSito? inCorso = Cantiere.TurnoAlle(ora);
            foreach (var voce in Turni) voce.InCorso = voce.Turno == inCorso;
            FuoriTurno = inCorso is null;
            TurnoInCorso = Cantiere.DescriviTurno(ora);
        }

        private void OnOrologioCambiato(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(OrologioCornice.Ora) && _orologio is not null)
                Aggiorna(TimeOnly.FromDateTime(_orologio.Adesso));
        }

        public void Dispose()
        {
            if (_orologio is not null) _orologio.PropertyChanged -= OnOrologioCambiato;
        }
    }
}
