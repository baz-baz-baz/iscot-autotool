using System;
using System.Windows.Input;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Pagine
{
    /// <summary>
    /// Lo stato di blocco della pagina Sviluppo di IMC Fiorenza, con la sua copia della password (AUDIT_SITI.md §7, Z10):
    /// sbloccare Sviluppo in un cantiere non lo sblocca nell'altro. Uno per attivazione del sito. Dal thread UI.
    /// </summary>
    public sealed class SbloccoSviluppoFiorenza : ViewModelBase, ISbloccoSviluppo
    {
        /// <summary>Solo l'impronta: la password non è scritta da nessuna parte. Per cambiarla, vedi <see cref="ImprontaPassword.Crea"/>.</summary>
        private const string Impronta = "210000.z19a0YHlqZ+iLsIwch9B3Q==.TxtRKcdF6ZJufg0+19Y+YqLD+9Y0vu2rYvXO8CJzBqQ=";
        private readonly string _impronta;

        public SbloccoSviluppoFiorenza() : this(Impronta)
        {
        }

        /// <param name="impronta">Quella della password da chiedere: i test ne usano una loro.</param>
        internal SbloccoSviluppoFiorenza(string impronta)
        {
            _impronta = impronta;
            BloccaCommand = new RelayCommand(_ => Blocca());
        }

        private bool _sbloccato;
        public bool Sbloccato
        {
            get => _sbloccato;
            private set => SetProperty(ref _sbloccato, value);
        }

        private bool _passwordErrata;
        /// <summary>L'ultima password scritta era sbagliata: la pagina lo dice sotto il campo.</summary>
        public bool PasswordErrata
        {
            get => _passwordErrata;
            private set => SetProperty(ref _passwordErrata, value);
        }

        /// <summary>«Blocca di nuovo».</summary>
        public ICommand BloccaCommand { get; }

        /// <summary>Vero se <paramref name="password"/> è giusta e la pagina ora è sbloccata.</summary>
        public bool Sblocca(string? password)
        {
            if (ImprontaPassword.Verifica(password, _impronta))
            {
                Apri();
                return true;
            }

            PasswordErrata = true;
            return false;
        }

        /// <summary>La password è già stata controllata.</summary>
        internal void Apri()
        {
            PasswordErrata = false;
            Sbloccato = true;
        }

        public void Blocca()
        {
            PasswordErrata = false;
            Sbloccato = false;
        }

        /// <summary>L'utente ha ricominciato a scrivere: l'avviso della password errata sparisce.</summary>
        public void DimenticaErrore() => PasswordErrata = false;
    }
}
