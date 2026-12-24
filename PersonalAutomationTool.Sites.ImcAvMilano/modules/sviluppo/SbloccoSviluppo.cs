using System.Windows.Input;
using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Shell.Infrastruttura;
using PersonalAutomationTool.Shell.Siti;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Sviluppo
{
    /// <summary>
    /// Stato della pagina SVILUPPO dentro la finestra principale (redesign UI, §6.1-septuagies-quater di PROJECT_MEMORY.md):
    /// bloccata all'avvio, sbloccata con la password, di nuovo bloccata con «Blocca di nuovo» o appena la pagina
    /// viene lasciata. Così la password si chiede a ogni ingresso, come quando SVILUPPO era una finestra a parte.
    /// </summary>
    public sealed class SbloccoSviluppo : ViewModelBase, Shell.Siti.ISbloccoSviluppo
    {
        private readonly System.Func<string?, bool> _verifica;

        public SbloccoSviluppo() : this(AccessoSviluppo.Verifica)
        {
        }

        /// <param name="verifica">Se una password è quella giusta: i test ne usano una loro.</param>
        internal SbloccoSviluppo(System.Func<string?, bool> verifica)
        {
            _verifica = verifica;
            BloccaCommand = new RelayCommand(_ => Blocca());
        }

        private bool _sbloccato;
        public bool Sbloccato
        {
            get => _sbloccato;
            private set => SetProperty(ref _sbloccato, value);
        }

        private bool _passwordErrata;
        /// <summary>L'ultimo tentativo era sbagliato: la pagina lo dice sotto il campo, finché non si digita di nuovo.</summary>
        public bool PasswordErrata
        {
            get => _passwordErrata;
            private set => SetProperty(ref _passwordErrata, value);
        }

        public ICommand BloccaCommand { get; }

        /// <summary>Vero, e pagina sbloccata, solo con la password giusta (<see cref="AccessoSviluppo"/>).</summary>
        public bool Sblocca(string? password)
        {
            if (_verifica(password))
            {
                PasswordErrata = false;
                Sbloccato = true;
                return true;
            }

            PasswordErrata = true;
            return false;
        }

        public void Blocca()
        {
            PasswordErrata = false;
            Sbloccato = false;
        }

        /// <summary>Si sta digitando di nuovo: l'errore del tentativo precedente sparisce.</summary>
        public void DimenticaErrore() => PasswordErrata = false;
    }
}
