using System;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Shell.Siti
{
    /// <summary>
    /// Un servizio in background di un sito (AUDIT_SITI.md §4): watcher, timer, ricerche in Outlook. Parte quando il suo
    /// sito viene attivato e si ferma quando lo si lascia, rilasciando ogni file handle.
    /// </summary>
    public interface IServizioSito
    {
        /// <summary>Nome per il log degli errori, es. "sorveglianza della configurazione".</summary>
        string Nome { get; }

        /// <summary>
        /// Avvia il servizio. <paramref name="arresto"/> si annulla quando il sito viene lasciato: ogni lavoro in corso
        /// deve controllarlo prima di pubblicare un risultato. Chiamato fuori dal thread UI.
        /// </summary>
        Task AvviaAsync(ContestoServizi contesto, CancellationToken arresto);

        /// <summary>Ferma il servizio e ne attende la fine; deve essere rapido e non lanciare. Chiamato fuori dal thread UI.</summary>
        Task FermaAsync();
    }

    /// <summary>
    /// Un <see cref="IServizioSito"/> fatto di due azioni: come si avvia e come si ferma. Serve ad agganciare al ciclo di
    /// vita di un sito i servizi che esistevano già prima dei siti, senza cambiarne il funzionamento interno.
    /// </summary>
    public sealed class ServizioSito : IServizioSito
    {
        private readonly Func<ContestoServizi, CancellationToken, Task> _avvia;
        private readonly Func<Task> _ferma;

        /// <param name="nome">Per il log degli errori.</param>
        /// <param name="avvia">Avvio, fuori dal thread UI; il token si annulla quando il sito viene lasciato.</param>
        /// <param name="ferma">Arresto, fuori dal thread UI: deve rilasciare watcher, timer e file.</param>
        public ServizioSito(string nome, Func<ContestoServizi, CancellationToken, Task> avvia, Func<Task> ferma)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nome);
            Nome = nome;
            _avvia = avvia ?? throw new ArgumentNullException(nameof(avvia));
            _ferma = ferma ?? throw new ArgumentNullException(nameof(ferma));
        }

        /// <summary>Per un servizio con avvio e arresto sincroni.</summary>
        public ServizioSito(string nome, Action avvia, Action ferma)
            : this(nome, AvvioSincrono(avvia), ArrestoSincrono(ferma))
        {
        }

        private static Func<ContestoServizi, CancellationToken, Task> AvvioSincrono(Action avvia)
        {
            ArgumentNullException.ThrowIfNull(avvia);
            return (_, _) =>
            {
                avvia();
                return Task.CompletedTask;
            };
        }

        private static Func<Task> ArrestoSincrono(Action ferma)
        {
            ArgumentNullException.ThrowIfNull(ferma);
            return () =>
            {
                ferma();
                return Task.CompletedTask;
            };
        }

        public string Nome { get; }

        public Task AvviaAsync(ContestoServizi contesto, CancellationToken arresto) => _avvia(contesto, arresto);

        public Task FermaAsync() => _ferma();
    }
}
