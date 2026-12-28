using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PersonalAutomationTool.Sites.ImcFiorenza.Rete
{
    /// <summary>L'identità con cui il server si è presentato.</summary>
    /// <param name="Tipo">Es. «Chiave SSH del server».</param>
    /// <param name="Approvata">Quella già approvata in passato; vuota se è la prima volta.</param>
    public sealed record IdentitaServer(string Tipo, string Impronta, string Approvata)
    {
        public bool Cambiata => Approvata.Length > 0;
    }

    /// <summary>
    /// Tutto ciò che IMC Fiorenza può fare su un server: entrare, guardare la cartella in cui il server mette l'utente, aggiungerci un file
    /// nuovo, uscire. Non c'è modo di eliminare, rinominare, spostare, sovrascrivere, cambiare cartella o permessi: qui quelle operazioni non
    /// esistono. Bloccante, da un solo thread, mai quello dell'interfaccia: ciò che è in corso si interrompe con l'annullamento ricevuto alla nascita.
    /// </summary>
    internal interface IClientSoloAggiunta : IDisposable
    {
        void Connetti();

        /// <summary>I nomi di ciò che c'è nella cartella iniziale.</summary>
        IReadOnlyList<string> Elenca();

        bool Esiste(string nome);

        /// <summary>Quanti byte ha un file della cartella iniziale; null se il server non lo dice. Guarda e basta.</summary>
        long? Dimensione(string nome);

        /// <summary>Aggiunge un file. Falso se nel frattempo ne è comparso uno con quel nome: quello resta com'è.</summary>
        /// <param name="inviati">Quanti byte sono passati. Può arrivare da un thread della libreria: non deve lanciare.</param>
        bool Aggiungi(Stream contenuto, string nome, Action<long> inviati);
    }

    /// <summary>Riferisce subito, sul thread che lo chiama: <see cref="Progress{T}"/> passerebbe da altri, senza un ordine.</summary>
    internal sealed class Progresso<T>(Action<T> azione) : IProgress<T>
    {
        public void Report(T value) => azione(value);
    }

    /// <summary>Gli unici nomi che possono arrivare al server.</summary>
    internal static class NomeRemoto
    {
        private const string Estensione = ".zip";

        /// <summary>Un nome semplice che finisce in <c>.zip</c>: niente cartelle, «..», caratteri di controllo (in FTP sarebbero altri comandi).</summary>
        public static bool Valido(string? nome) =>
            nome is not null && nome.Length > Estensione.Length && nome.EndsWith(Estensione, StringComparison.OrdinalIgnoreCase)
            && nome == nome.Trim() && nome.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
            && !nome.Contains("..", StringComparison.Ordinal) && !nome.Any(char.IsControl);

        /// <summary>L'ultima difesa, nei client: un nome non valido non arriva mai al server.</summary>
        public static string Verifica(string nome) =>
            Valido(nome) ? nome : throw new ArgumentException("Sul server si aggiungono solo file .zip con un nome semplice, senza cartelle.", nameof(nome));
    }
}
