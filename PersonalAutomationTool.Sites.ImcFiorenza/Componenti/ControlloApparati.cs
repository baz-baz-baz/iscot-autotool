using System;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Componenti
{
    /// <summary>L'ultima difesa prima di un documento o di una mail: un apparato vale solo se è nel catalogo dei treni su cui si lavora. Funzioni pure.</summary>
    internal static class ControlloApparati
    {
        /// <summary>Perché un apparato non può stare in un documento di quella famiglia; null se può, o se non c'è nessun apparato.</summary>
        /// <param name="famiglia">Null se non si sa di quale treno è.</param>
        /// <param name="scritto">Come quel documento scrive i nomi del catalogo, se in un altro modo.</param>
        public static string? Problema(Func<FamigliaTreni, CatalogoComponenti?> cataloghi, FamigliaTreni? famiglia, string nome, string pn, Func<string, string>? scritto = null)
        {
            (nome, pn) = (nome.Trim(), pn.Trim());
            if (nome.Length == 0 && pn.Length == 0) return null;
            string quale = $"«{nome}»" + (pn.Length == 0 ? " senza P/N" : $" (P/N {pn})");
            if (famiglia is not { } sua) return $"{quale}: non si capisce di quale treno è, e non si può controllare";
            if (cataloghi(sua) is not { } catalogo) return $"{quale}: il catalogo {sua.Nome()} non c'è ancora, e non si può controllare. Arriva da «{Condivisi.CartellaCondivisa.NomeComponenti}» nella cartella SharePoint";
            return catalogo.Trova(nome, pn, scritto) is null ? $"{quale} non è nel catalogo {sua.Nome()}: sceglilo dall'elenco" : null;
        }
    }
}
