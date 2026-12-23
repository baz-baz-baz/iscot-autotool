using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Tests.Shell
{
    /// <summary>
    /// Siti finti per le prove della shell (AUDIT_SITI.md §7.3): nessun servizio, nessun file fuori dalla loro cartella,
    /// e ogni chiamata del contratto annotata in un <see cref="Diario"/> condiviso, in ordine anche fra siti diversi.
    /// </summary>
    internal static class SitiDiProva
    {
        public static readonly SiteDescriptor Alfa = new(SiteId.Da("sito_alfa"), "Sito Alfa", "Ruolo Alfa",
            [new TurnoSito("Turno unico", new TimeOnly(8, 0), new TimeOnly(17, 0))], []);

        public static readonly SiteDescriptor Beta = new(SiteId.Da("sito_beta"), "Sito Beta", "Ruolo Beta", [], []);

        /// <summary>Un host senza finestra, nella cartella del sito sotto la radice di prova.</summary>
        public static ISiteHost Host(SiteDescriptor sito) => new HostSpento(CartellaDati.CartellaSito(sito.Id), Dispatcher.CurrentDispatcher);
    }

    /// <summary>Le chiamate ricevute dai moduli di prova, nell'ordine in cui sono arrivate. Thread-safe.</summary>
    internal sealed class Diario
    {
        private readonly List<string> _righe = [];

        public void Scrivi(string riga)
        {
            lock (_righe) _righe.Add(riga);
        }

        public IReadOnlyList<string> Righe
        {
            get { lock (_righe) return _righe.ToArray(); }
        }

        public void Svuota()
        {
            lock (_righe) _righe.Clear();
        }
    }

    /// <summary>Il profilo di un sito di prova: in memoria, il cognome obbligatorio come per i siti veri.</summary>
    internal sealed class ProfiloDiProva : ViewModelBase, IProfiloSito
    {
        private string _nome = string.Empty;
        private string _cognome = string.Empty;
        private string _cid = string.Empty;

        public string Nome => _nome;
        public string Cognome => _cognome;
        public string Cid => _cid;
        public bool Vuoto => _cognome.Length == 0;
        public string NomeCompleto => $"{_nome} {_cognome}".Trim();
        public string Iniziali => string.Concat(new[] { _nome, _cognome }.Where(p => p.Length > 0).Select(p => char.ToUpperInvariant(p[0])));
        public string Suggerimento => "Profilo del sito di prova";
        public string Spiegazione => "Il nome resta in questo sito.";
        public string SpiegazioneImpostazioni => "Il nome resta in questo sito.";
        public string NotaCognome => string.Empty;

        public string? Salva(string nome, string cognome, string cid)
        {
            if (string.IsNullOrWhiteSpace(cognome)) return "Scrivi il cognome.";
            _nome = nome.Trim();
            _cognome = cognome.Trim();
            _cid = cid.Trim();
            OnPropertyChanged(string.Empty);
            return null;
        }
    }

    /// <summary>Lo sblocco di Sviluppo di un sito di prova: si sblocca da codice, si blocca come quello vero.</summary>
    internal sealed class SbloccoDiProva : ViewModelBase, ISbloccoSviluppo
    {
        private bool _sbloccato;

        public bool Sbloccato
        {
            get => _sbloccato;
            private set => SetProperty(ref _sbloccato, value);
        }

        public void Sblocca() => Sbloccato = true;

        public void Blocca() => Sbloccato = false;
    }

    /// <summary>
    /// Un modulo di sito finto. Due voci (<see cref="ChiaveIniziale"/>, <see cref="ChiaveSecondaria"/>) con una pagina
    /// ciascuna, creata alla prima apertura; un'operazione in corso, modifiche non salvate, un'attivazione che fallisce o
    /// una disattivazione lenta si preparano dalle proprietà prima del cambio di sito.
    /// </summary>
    internal sealed class ModuloDiProva : ISiteModule
    {
        public const string ChiaveIniziale = "inizio";
        public const string ChiaveSecondaria = "seconda";

        private readonly Diario _diario;
        private readonly string _sigla;
        private readonly Dictionary<string, FrameworkElement> _pagine = [];

        public ModuloDiProva(SiteDescriptor descrittore, Diario diario)
        {
            Descrittore = descrittore ?? throw new ArgumentNullException(nameof(descrittore));
            _diario = diario ?? throw new ArgumentNullException(nameof(diario));
            _sigla = descrittore.Id.Valore;

            VociNavigazione =
            [
                new VoceNavigazione(TipoVoce.Voce, ChiaveIniziale, $"Inizio di {descrittore.Nome}", "\uE80F"),
                new VoceNavigazione(TipoVoce.Voce, ChiaveSecondaria, $"Seconda di {descrittore.Nome}", "\uE8A5"),
            ];
            VociBarraStato = [new VoceBarraStato(ChiaveIniziale, $"Stato di {descrittore.Nome}", LivelloStato.Ok)];
        }

        public SiteDescriptor Descrittore { get; }

        /// <summary>L'host ricevuto all'attivazione; nullo prima e dopo.</summary>
        public ISiteHost? Host { get; private set; }

        public bool Attivo => Host is not null;
        public bool Smaltito { get; private set; }

        /// <summary>Se impostata, l'attivazione lancia questa eccezione.</summary>
        public Exception? ErroreAttivazione { get; set; }

        /// <summary>Se impostato, la disattivazione attende questo compito (un sito lento a fermarsi).</summary>
        public Task? AttesaDisattivazione { get; set; }

        /// <summary>Chiamata in fondo all'attivazione, per guardare lo stato del mondo in quel momento.</summary>
        public Action<ModuloDiProva>? AllAttivazione { get; set; }

        public string? Operazione { get; set; }
        public string? Modifiche { get; set; }
        public string? Lavoro { get; set; }
        public int Badge { get; set; }

        public List<object?> ClicNotifiche { get; } = [];
        public List<string> PagineMostrate { get; } = [];
        public List<bool> Visibilita { get; } = [];

        public ProfiloDiProva ProfiloDiProva { get; } = new();
        public SbloccoDiProva SbloccoDiProva { get; } = new();

        public IReadOnlyList<VoceNavigazione> VociNavigazione { get; }
        public string VoceIniziale => ChiaveIniziale;
        public IReadOnlyList<VoceBarraStato> VociBarraStato { get; }
        public IReadOnlyList<PuntoStato> AvvisiImpostazioni { get; } = [];
        public int ContatoreBadge => Badge;
        public IProfiloSito Profilo => ProfiloDiProva;
        public ISbloccoSviluppo Sviluppo => SbloccoDiProva;
        public string? LavoroInBackground => Lavoro;
        public string? AvvisoUscita => Lavoro is null ? null : $"Smetterà di {Lavoro}.";
        public string SegnapostoRicerca => $"Cerca in {Descrittore.Nome}…";

        public string? OperazioneInCorso
        {
            get
            {
                _diario.Scrivi($"{_sigla}:operazione");
                return Operazione;
            }
        }

        public async Task AttivaAsync(ISiteHost host, CancellationToken annullamento)
        {
            ObjectDisposedException.ThrowIf(Smaltito, this);
            _diario.Scrivi($"{_sigla}:attiva");
            if (ErroreAttivazione is { } errore) throw errore;
            Host = host;
            AllAttivazione?.Invoke(this);
            await Task.CompletedTask;
        }

        public async Task DisattivaAsync()
        {
            _diario.Scrivi($"{_sigla}:disattiva");
            if (AttesaDisattivazione is { } attesa) await attesa;
            Host = null;
            foreach (var pagina in _pagine.Values) pagina.DataContext = null;
            _pagine.Clear();
        }

        public ValueTask DisposeAsync()
        {
            _diario.Scrivi($"{_sigla}:dispose");
            Smaltito = true;
            Host = null;
            return ValueTask.CompletedTask;
        }

        public PaginaSito? ApriPagina(string chiave)
        {
            if (chiave is not (ChiaveIniziale or ChiaveSecondaria) || !Attivo) return null;
            if (!_pagine.TryGetValue(chiave, out var contenuto))
            {
                contenuto = new TextBlock { Text = $"{chiave} di {Descrittore.Nome}", Tag = this };
                _pagine[chiave] = contenuto;
            }

            string titolo = chiave == ChiaveIniziale ? "Inizio" : "Seconda";
            return new PaginaSito(contenuto, titolo, VoceEvidenziata: chiave);
        }

        public void PaginaMostrata(string chiave) => PagineMostrate.Add(chiave);

        public FrameworkElement CreaPaginaSviluppo() => new TextBlock { Text = $"Sviluppo di {Descrittore.Nome}", Tag = this };

        public FrameworkElement? CreaSezioneImpostazioni() => new TextBlock { Text = $"Impostazioni di {Descrittore.Nome}", Tag = this };

        public string? ModificheNonSalvate()
        {
            _diario.Scrivi($"{_sigla}:modifiche");
            return Modifiche;
        }

        public void GestisciClicNotifica(object? contesto) => ClicNotifiche.Add(contesto);

        public IEnumerable<VoceRicerca> VociRicerca()
        {
            var host = Host;
            if (host is null) yield break;
            yield return new VoceRicerca("VAI A", $"Seconda di {Descrittore.Nome}", "\uE8A5", () => host.Naviga(ChiaveSecondaria));
        }

        public void VisibilitaCambiata(bool inVista) => Visibilita.Add(inVista);

        public override string ToString() => $"Modulo di prova di {Descrittore.Nome}";
    }
}
