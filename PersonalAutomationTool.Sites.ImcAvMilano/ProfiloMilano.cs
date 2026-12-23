using System;
using System.ComponentModel;
using System.IO;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Eventi;
using PersonalAutomationTool.Sites.ImcAvMilano.Core.Profilo;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano
{
    /// <summary>
    /// Il profilo di IMC AV Milano come lo vede la shell: lo stesso <see cref="ProfiloUtenteCorrente"/> di sempre, il cui
    /// cognome è l'«Utente» di Nuovo intervento e di «Verifica eseguita». Segue le modifiche fatte altrove (bus di Milano).
    /// Uno per attivazione. Dal thread UI.
    /// </summary>
    public sealed class ProfiloMilano : ViewModelBase, IProfiloSito, IDisposable
    {
        private readonly ProfiloUtenteCorrente _corrente;
        private readonly IDisposable _sottoscrizione;
        private ProfiloUtente _profilo;

        public ProfiloMilano(ProfiloUtenteCorrente corrente, EventBus bus)
        {
            _corrente = corrente ?? throw new ArgumentNullException(nameof(corrente));
            ArgumentNullException.ThrowIfNull(bus);
            _profilo = _corrente.Profilo;
            _sottoscrizione = bus.Sottoscrivi<ProfiloUtenteCambiato>(e => Imposta(e.Nuovo));
        }

        public string Nome => _profilo.Nome;
        public string Cognome => _profilo.Cognome;
        public string Cid => _profilo.Cid;
        public bool Vuoto => _profilo.IsVuoto;
        public string NomeCompleto => _profilo.NomeCompleto;
        public string Iniziali => _profilo.Iniziali;

        public string Suggerimento =>
            "Il tuo profilo, ricordato anche a PC spento. Il cognome è l'«Utente» di Nuovo intervento e di «Verifica eseguita»; nome e cognome vanno nel Passaggio consegne";

        public string Spiegazione =>
            "Resta salvato su questo PC anche dopo averlo spento. Il cognome è l'«Utente» di Nuovo intervento e di «Verifica eseguita»; nome e cognome vanno nel Passaggio consegne. Ogni campo resta modificabile, per chi lavora sugli interventi di un collega.";

        public string SpiegazioneImpostazioni =>
            " — il cognome è l'«Utente» di Nuovo intervento e di «Verifica eseguita»; nome e cognome vanno nel Passaggio consegne. Resta salvato su questo PC anche dopo averlo spento, e ogni campo resta modificabile.";

        public string NotaCognome => "· è l'«Utente»";

        public string? Salva(string nome, string cognome, string cid)
        {
            var profilo = new ProfiloUtente(nome ?? string.Empty, cognome ?? string.Empty, cid ?? string.Empty);
            if (profilo.ErroreSalvataggio() is { } errore) return errore;

            try
            {
                _corrente.Imposta(profilo);
                Imposta(_corrente.Profilo);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return $"Impossibile salvare il profilo: {ex.Message}";
            }
        }

        private void Imposta(ProfiloUtente nuovo)
        {
            if (nuovo == _profilo) return;
            _profilo = nuovo;
            OnPropertyChanged(string.Empty);
        }

        public void Dispose() => _sottoscrizione.Dispose();
    }
}
