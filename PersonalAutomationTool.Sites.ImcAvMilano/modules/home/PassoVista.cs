using PersonalAutomationTool.Sites.ImcAvMilano.Core;
using PersonalAutomationTool.Sites.ImcAvMilano.Modules.Panoramica;
using PersonalAutomationTool.Shell.Infrastruttura;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Modules.Home
{
    /// <summary>
    /// Un passo dell'avanzamento come lo mostra la pagina Interventi: tacca nella lista, bottone numerato nella pipeline
    /// del dettaglio, che porta alla scheda dove il passo si fa (§6.1-septuagies-quater di PROJECT_MEMORY.md).
    /// </summary>
    /// <param name="Prossimo">È il primo passo non ancora fatto: la pipeline lo evidenzia.</param>
    public sealed record PassoVista(int Numero, string Nome, StatoPasso Stato, string Dettaglio, bool Prossimo, SchedaIntervento Scheda)
    {
        public bool Fatto => Stato == StatoPasso.Fatto;

        /// <summary>La scheda di un passo di <see cref="AvanzamentoIntervento"/>, dal nome del passo.</summary>
        public static SchedaIntervento SchedaDi(string nomePasso) => nomePasso switch
        {
            "Email" => SchedaIntervento.Email,
            "Archivio ZIP" or "Inviato in rete" => SchedaIntervento.Archivio,
            _ => SchedaIntervento.File,
        };
    }

    /// <summary>Un filtro della lista degli interventi: "Tutti" (<see cref="Flotta"/> null) o una flotta.</summary>
    public sealed class FiltroFlotta(string? flotta, string etichetta, int conteggio) : ViewModelBase
    {
        public string? Flotta { get; } = flotta;
        public string Etichetta { get; } = etichetta;
        public int Conteggio { get; } = conteggio;

        private bool _attivo;
        public bool Attivo { get => _attivo; set => SetProperty(ref _attivo, value); }
    }
}
