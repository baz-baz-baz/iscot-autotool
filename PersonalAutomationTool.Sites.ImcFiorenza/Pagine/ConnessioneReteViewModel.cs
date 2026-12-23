using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Sites.ImcFiorenza.Rete;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// La finestra della connessione per «LOG e DUMP in rete», con i campi di FileZilla. Tutto nasce vuoto; ciò che si salva resta su questo PC,
    /// cifrato (<see cref="ArchivioRete"/>). Dal thread UI; la prova della connessione avviene fuori.
    /// </summary>
    public sealed class ConnessioneReteViewModel : ViewModelBase
    {
        private readonly ArchivioRete _archivio;
        private readonly LogDumpInRete _rete;
        private readonly Action<string, Exception?> _anomalia;
        private readonly Func<string, bool> _conferma;

        /// <summary>Il server di cui il tecnico ha approvato l'identità.</summary>
        private ConfigurazioneRete _approvato;

        /// <param name="conferma">Una domanda Sì/No.</param>
        internal ConnessioneReteViewModel(ArchivioRete archivio, LogDumpInRete rete, Action<string, Exception?> anomalia, Func<string, bool> conferma)
        {
            (_archivio, _rete, _anomalia, _conferma) = (archivio, rete, anomalia, conferma);
            var salvata = archivio.Leggi(out string? problema);
            _approvato = salvata ?? new ConfigurazioneRete();
            (_protocollo, _host, _porta, _utente, _password) = (_approvato.Protocollo, _approvato.Host, _approvato.Porta, _approvato.Utente, _approvato.Password);
            (_salvata, _errore, _messaggio) = (salvata is not null || problema is not null, problema is not null, problema ?? string.Empty);

            SalvaCommand = new RelayCommand(_ => Salva(), _ => !InCorso);
            TestaCommand = new RelayCommand(_ => _ = TestaAsync(), _ => !InCorso);
            CancellaCommand = new RelayCommand(_ => Cancella(), _ => !InCorso && Salvata);
        }

        /// <summary>Salvata: la finestra si può chiudere.</summary>
        public event EventHandler? Chiudi;

        public ICommand SalvaCommand { get; }
        public ICommand TestaCommand { get; }
        public ICommand CancellaCommand { get; }

        public IReadOnlyList<KeyValuePair<ProtocolloRete, string>> Protocolli => ConfigurazioneRete.Protocolli;

        private ProtocolloRete _protocollo;
        public ProtocolloRete Protocollo
        {
            get => _protocollo;
            set
            {
                Cambia(ref _protocollo, value);
                OnPropertyChanged(nameof(AiutoPorta));
                OnPropertyChanged(nameof(InChiaro));
            }
        }

        private string _host;
        public string Host { get => _host; set => Cambia(ref _host, value ?? string.Empty); }

        private string _porta;
        public string Porta { get => _porta; set => Cambia(ref _porta, value ?? string.Empty); }

        /// <summary>La porta che si usa lasciando vuoto il campo.</summary>
        public string AiutoPorta => $"vuota = {ConfigurazioneRete.PortaSolita(Protocollo)}";

        /// <summary>FTP semplice: password e file viaggiano senza cifratura.</summary>
        public bool InChiaro => Protocollo == ProtocolloRete.Ftp;

        private string _utente;
        public string Utente { get => _utente; set => Cambia(ref _utente, value ?? string.Empty); }

        private string _password;
        /// <summary>La finestra non la mostra mai in chiaro.</summary>
        public string Password { get => _password; set => Cambia(ref _password, value ?? string.Empty); }

        private bool _salvata;
        /// <summary>Su questo PC c'è una connessione salvata.</summary>
        public bool Salvata { get => _salvata; private set => SetProperty(ref _salvata, value); }

        private string _messaggio;
        public string Messaggio { get => _messaggio; private set { if (SetProperty(ref _messaggio, value)) OnPropertyChanged(nameof(HaMessaggio)); } }
        public bool HaMessaggio => Messaggio.Length > 0;

        private bool _errore;
        public bool Errore { get => _errore; private set => SetProperty(ref _errore, value); }

        private bool _inCorso;
        public bool InCorso { get => _inCorso; private set { if (SetProperty(ref _inCorso, value)) CommandManager.InvalidateRequerySuggested(); } }

        private void Cambia<T>(ref T campo, T valore, [System.Runtime.CompilerServices.CallerMemberName] string? proprieta = null)
        {
            if (SetProperty(ref campo, valore, proprieta)) Mostra(string.Empty, errore: false);
        }

        private void Mostra(string messaggio, bool errore)
        {
            Errore = errore;
            Messaggio = messaggio;
        }

        /// <summary>Ciò che è scritto adesso. L'identità approvata vale solo per il server di cui è.</summary>
        private ConfigurazioneRete Attuale()
        {
            var attuale = new ConfigurazioneRete { Protocollo = Protocollo, Host = Host.Trim(), Porta = Porta.Trim(), Utente = Utente.Trim(), Password = Password };
            return attuale.StessoServer(_approvato) ? attuale with { Impronta = _approvato.Impronta } : attuale;
        }

        private void Salva()
        {
            var attuale = Attuale();
            if (attuale.Problema() is { } problema)
            {
                Mostra(problema, errore: true);
                return;
            }
            try
            {
                _archivio.Salva(attuale);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalia("IMC Fiorenza: connessione di rete non salvata", ex);
                Mostra($"Non salvata: {ex.Message}", errore: true);
                return;
            }
            Salvata = true;
            Mostra("Salvata su questo PC, con la password cifrata.", errore: false);
            Chiudi?.Invoke(this, EventArgs.Empty);
        }

        internal async Task TestaAsync()
        {
            var attuale = Attuale();
            if (attuale.Problema() is { } problema)
            {
                Mostra(problema, errore: true);
                return;
            }
            Mostra("Mi collego…", errore: false);
            InCorso = true;
            try
            {
                var (elementi, errore, impronta) = await _rete.ProvaAsync(attuale);
                if (errore is null) _approvato = attuale with { Impronta = impronta };
                Mostra(errore is null
                    ? $"Connessione riuscita: nella cartella iniziale del server {(elementi == 1 ? "c'è 1 elemento" : $"ci sono {elementi} elementi")}. Non è stato scritto nulla. Ora puoi salvare."
                    : $"Connessione non riuscita: {errore}", errore is not null);
            }
            finally
            {
                InCorso = false;
            }
        }

        private void Cancella()
        {
            if (!_conferma("Cancellare da questo PC la connessione salvata, password compresa? Sul server non cambia nulla.")) return;
            try
            {
                _archivio.Cancella();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _anomalia("IMC Fiorenza: connessione di rete non cancellata", ex);
                Mostra($"Non cancellata: {ex.Message}", errore: true);
                return;
            }
            _approvato = new ConfigurazioneRete();
            Protocollo = ProtocolloRete.Sftp;
            Host = Porta = Utente = Password = string.Empty;
            Salvata = false;
            Mostra("Dati cancellati da questo PC.", errore: false);
        }
    }
}
