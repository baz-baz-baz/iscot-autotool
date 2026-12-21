using System;
using System.Collections.Generic;

namespace PersonalAutomationTool.Shell.Infrastruttura
{
    /// <summary>
    /// Viste di primo livello già create, una sola istanza per tipo (§2.3 e §5.8 di PROJECT_MEMORY.md):
    /// evita di ricostruirle a ogni navigazione e conserva ciò che l'utente vi ha lasciato, comprese le
    /// modifiche non ancora salvate. Ogni sito ne ha una per attivazione (e le sue pagine annidate la propria): si smaltisce
    /// lasciando il sito.
    /// </summary>
    public sealed class CacheViste : IDisposable
    {
        private readonly Dictionary<Type, object> _viste = new();

        /// <summary>La vista di tipo <typeparamref name="T"/>, creata alla prima richiesta.</summary>
        public T Ottieni<T>() where T : class, new()
        {
            if (_viste.TryGetValue(typeof(T), out var esistente)) return (T)esistente;

            var nuova = new T();
            _viste[typeof(T)] = nuova;
            return nuova;
        }

        /// <summary>La vista di tipo <typeparamref name="T"/> se è già stata creata, altrimenti null (senza crearla).</summary>
        public T? Trova<T>() where T : class =>
            _viste.TryGetValue(typeof(T), out var esistente) ? (T)esistente : null;

        /// <summary>
        /// Rilascia le risorse delle viste che ne possiedono (sottoscrizioni al bus, connessione SQLite di
        /// DATABASE). Va chiamato quando chi possiede la cache smette di esistere: lasciando il sito, o all'uscita. Un
        /// errore in una vista non impedisce di rilasciare le altre. Idempotente.
        /// </summary>
        public void Dispose()
        {
            foreach (object vista in _viste.Values)
            {
                if (vista is not IDisposable risorsa) continue;

                try
                {
                    risorsa.Dispose();
                }
                catch (Exception ex)
                {
                    CrashReporter.RegistraAnomalia($"Chiusura: rilascio delle risorse di {vista.GetType().Name} non riuscito", ex);
                }
            }

            _viste.Clear();
        }
    }
}
