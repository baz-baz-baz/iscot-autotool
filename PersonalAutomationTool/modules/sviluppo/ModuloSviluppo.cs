using System;

namespace PersonalAutomationTool.Modules.Sviluppo
{
    /// <summary>Ciò che <see cref="ModuloSviluppo"/> deve sapere della finestra SVILUPPO.</summary>
    public interface IFinestraSviluppo
    {
        event EventHandler? Closed;

        void Show();

        /// <summary>Ripristinata se ridotta a icona, e sopra le altre con il focus.</summary>
        void MostraInPrimoPiano();

        void Close();
    }

    /// <summary>
    /// Regole di apertura e chiusura del modulo SVILUPPO (§6.1-quinquagies-bis di PROJECT_MEMORY.md), separate
    /// dalla UI per poterle verificare con xUnit:
    /// <list type="bullet">
    /// <item>la password viene chiesta <b>a ogni</b> clic, anche a finestra già aperta;</item>
    /// <item>la finestra è <b>una sola</b>: se è già aperta viene portata in primo piano;</item>
    /// <item>chiuderla non tocca il resto dell'applicazione, e il clic successivo ne apre una nuova;</item>
    /// <item>alla chiusura vera dell'applicazione (<see cref="Dispose"/>) si chiude anche lei, e da quel
    /// momento non se ne aprono altre.</item>
    /// </list>
    /// </summary>
    public sealed class ModuloSviluppo : IDisposable
    {
        private readonly Func<bool> _autentica;
        private readonly Func<IFinestraSviluppo> _creaFinestra;
        private IFinestraSviluppo? _finestra;
        private bool _chiuso;

        /// <param name="autentica">Chiede la password all'utente: vero solo se è quella corretta.</param>
        /// <param name="creaFinestra">Costruisce la finestra, senza mostrarla.</param>
        public ModuloSviluppo(Func<bool> autentica, Func<IFinestraSviluppo> creaFinestra)
        {
            _autentica = autentica;
            _creaFinestra = creaFinestra;
        }

        public void Apri()
        {
            if (_chiuso || !_autentica()) return;

            // Il dialog della password è modale ma non ferma il resto: "Esci definitivamente" dall'area di
            // notifica può aver chiuso l'applicazione mentre era aperto.
            if (_chiuso) return;

            if (_finestra is { } giaAperta)
            {
                giaAperta.MostraInPrimoPiano();
                return;
            }

            IFinestraSviluppo nuova = _creaFinestra();
            nuova.Closed += OnFinestraChiusa;
            _finestra = nuova;
            nuova.Show();
        }

        private void OnFinestraChiusa(object? sender, EventArgs e)
        {
            if (sender is IFinestraSviluppo chiusa) chiusa.Closed -= OnFinestraChiusa;
            if (ReferenceEquals(sender, _finestra)) _finestra = null;
        }

        public void Dispose()
        {
            _chiuso = true;
            _finestra?.Close();
        }
    }
}
