using System;
using System.Collections.Generic;

namespace PersonalAutomationTool.Sites.ImcAvMilano.Core.Condivisi
{
    /// <summary>La rubrica di Milano: la tabella <c>indirizzi_email</c> di <c>emails.db</c>, un contatto per indirizzo.</summary>
    internal sealed class FonteRubrica(string cartellaSnapshot, string percorsoLocale)
        : FonteTabella("Rubrica", CartellaCondivisa.NomeRubrica, cartellaSnapshot, percorsoLocale)
    {
        protected override string Tabella => "indirizzi_email";

        protected override IReadOnlyList<string> Colonne { get; } = ["nome", "email", "categoria"];

        protected override string SqlCreazione =>
            "CREATE TABLE IF NOT EXISTS indirizzi_email (id INTEGER PRIMARY KEY AUTOINCREMENT, nome TEXT, email TEXT, categoria TEXT);";

        protected override string Chiave(RigaDati riga) => riga.Valori[1].Trim();

        protected override string? Difetto(RigaDati riga) => EIndirizzo(riga.Valori[1]) ? null : "l'indirizzo email manca o non è valido";

        /// <summary>Un controllo di forma, non di esistenza: qualcosa, una chiocciola, un dominio con il punto, niente spazi.</summary>
        internal static bool EIndirizzo(string testo)
        {
            testo = testo.Trim();
            int chiocciola = testo.IndexOf('@', StringComparison.Ordinal);
            return chiocciola > 0 && chiocciola == testo.LastIndexOf('@') && testo.LastIndexOf('.') > chiocciola + 1 &&
                   !testo.EndsWith('.') && !testo.Contains(' ', StringComparison.Ordinal) && !testo.Contains(';', StringComparison.Ordinal);
        }
    }
}
