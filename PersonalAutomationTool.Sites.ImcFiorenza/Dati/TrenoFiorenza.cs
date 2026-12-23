namespace PersonalAutomationTool.Sites.ImcFiorenza.Dati
{
    /// <summary>Un treno di IMC Fiorenza, com'è nella tabella <c>flotte</c>.</summary>
    /// <param name="Tipo">ETR421, ETR521, ETR521-S1.</param>
    /// <param name="Software">Per esteso, com'è nel report interventi; vuoto se nel database non c'è.</param>
    public sealed record TrenoFiorenza(string Tipo, long Numero, string Software);
}
