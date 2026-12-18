using System;
using System.Threading;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Core.Cantieri
{
    /// <summary>
    /// Un <see cref="IServizioCantiere"/> fatto di due azioni: come si avvia e come si ferma. Serve ad agganciare al ciclo
    /// di vita di un cantiere i servizi che esistevano già prima dei cantieri (watcher, monitor, ricerche in Outlook),
    /// senza cambiarne il funzionamento interno.
    /// </summary>
    public sealed class ServizioCantiere : IServizioCantiere
    {
        private readonly Func<ContestoCantiere, CancellationToken, Task> _avvia;
        private readonly Func<Task> _ferma;

        /// <param name="nome">Per il log degli errori, es. "sorveglianza di LOG &amp; DUMP".</param>
        /// <param name="avvia">Avvio, fuori dal thread UI; il token si annulla quando il cantiere viene lasciato.</param>
        /// <param name="ferma">Arresto, fuori dal thread UI: deve rilasciare watcher, timer e file.</param>
        public ServizioCantiere(string nome, Func<ContestoCantiere, CancellationToken, Task> avvia, Func<Task> ferma)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nome);
            Nome = nome;
            _avvia = avvia ?? throw new ArgumentNullException(nameof(avvia));
            _ferma = ferma ?? throw new ArgumentNullException(nameof(ferma));
        }

        /// <summary>Per un servizio con avvio e arresto sincroni.</summary>
        public ServizioCantiere(string nome, Action avvia, Action ferma)
            : this(nome, AvvioSincrono(avvia), ArrestoSincrono(ferma))
        {
        }

        private static Func<ContestoCantiere, CancellationToken, Task> AvvioSincrono(Action avvia)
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

        public Task AvviaAsync(ContestoCantiere contesto, CancellationToken arresto) => _avvia(contesto, arresto);

        public Task FermaAsync() => _ferma();
    }
}
