using Libert.MiniJeux.Regles;

namespace Libert.MiniJeux;

/// <summary>Cycle de vie d'une partie.</summary>
public enum MiniJeuEtatPartie
{
    /// <summary>Créée, pas encore démarrée.</summary>
    Creee,

    /// <summary>En cours : une étape est active.</summary>
    EnCours,

    /// <summary>Toutes les étapes sont terminées ; le résultat est disponible.</summary>
    Terminee,
}

/// <summary>
/// Moteur d'une partie de mini-jeu. Il ne connaît ni Godot ni l'affichage : l'hôte lui envoie
/// le temps écoulé et les actions du joueur, et lit son état pour l'afficher.
/// Toute la logique est déterministe pour une même suite d'entrées et un même générateur.
/// </summary>
public sealed class MiniJeuPartie
{
    /// <summary>Durée de la fenêtre de réaction : un délai au-delà donne un score nul.</summary>
    public const double DelaiReactionMaximal = 1.2;

    /// <summary>Premier signal de réaction : au plus tôt à cette date de l'étape.</summary>
    private const double SignalMinimal = 0.6;

    private readonly Random _aleatoire;
    private readonly List<EtapeScore> _scores = new();
    private readonly List<string> _examensChoisis = new();
    private int _index = -1;
    private double _tempsEtape;
    private double _tempsTotal;
    private double _instantSignal;
    private bool _reactionValidee;
    private JaugeOscillante? _jauge;
    private JaugeTension? _tension;
    private SequenceGestes? _sequence;

    public MiniJeuPartie(MiniJeuDefinition definition, Random aleatoire)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(aleatoire);
        if (!definition.Jouable)
        {
            throw new InvalidOperationException($"Le mini-jeu « {definition.Id} » n'est pas jouable : {definition.RaisonNonJouable}");
        }

        Definition = definition;
        _aleatoire = aleatoire;
    }

    public MiniJeuDefinition Definition { get; }

    public MiniJeuEtatPartie Etat { get; private set; } = MiniJeuEtatPartie.Creee;

    /// <summary>Index de l'étape active, ou -1 avant le démarrage.</summary>
    public int IndexEtape => _index;

    public MiniJeuEtape? EtapeCourante =>
        Etat == MiniJeuEtatPartie.EnCours ? Definition.Etapes[_index] : null;

    /// <summary>Temps écoulé dans l'étape active, en secondes.</summary>
    public double TempsEtape => _tempsEtape;

    /// <summary>Temps écoulé depuis le début de la partie, en secondes.</summary>
    public double TempsTotal => _tempsTotal;

    public JaugeOscillante? Jauge => _jauge;

    public JaugeTension? Tension => _tension;

    public SequenceGestes? Sequence => _sequence;

    /// <summary>Vrai quand le signal de réaction est visible et attend une validation.</summary>
    public bool SignalActif =>
        EtapeCourante?.Mode == MiniJeuObservationMode.Reaction
        && !_reactionValidee
        && _tempsEtape >= _instantSignal;

    /// <summary>Examens retenus dans l'étape courante, dans l'ordre de choix.</summary>
    public IReadOnlyList<string> ExamensChoisis => _examensChoisis;

    public IReadOnlyList<EtapeScore> Scores => _scores;

    public void Demarrer()
    {
        if (Etat != MiniJeuEtatPartie.Creee)
        {
            throw new InvalidOperationException("La partie est déjà démarrée.");
        }

        Etat = MiniJeuEtatPartie.EnCours;
        DemarrerEtape(0);
    }

    /// <summary>Fait avancer le temps. Une étape dépassée se termine avec le score qu'elle a.</summary>
    public void Avancer(double dt)
    {
        if (Etat != MiniJeuEtatPartie.EnCours || dt <= 0)
        {
            return;
        }

        MiniJeuEtape etape = Definition.Etapes[_index];
        _tempsEtape += dt;
        _tempsTotal += dt;
        _jauge?.Avancer(dt);
        _tension?.Avancer(dt);

        if (_tension is not null)
        {
            if (_tension.Terminee)
            {
                TerminerEtape(_tension.Score());
            }
            return;
        }

        if (etape.Type == MiniJeuEtapeType.Examens && _tempsEtape >= etape.Duree)
        {
            TerminerExamens();
            return;
        }

        if (_tempsEtape >= etape.Duree)
        {
            TerminerEtape(0.0);
        }
    }

    /// <summary>
    /// Validation principale (Espace, Entrée ou clic). Vrai si l'action a été prise en compte.
    /// </summary>
    public bool Valider()
    {
        MiniJeuEtape? etape = EtapeCourante;
        if (etape is null)
        {
            return false;
        }

        switch (etape.Type)
        {
            case MiniJeuEtapeType.Preparation:
                TerminerEtape(1.0);
                return true;

            case MiniJeuEtapeType.Precision:
                TerminerEtape(_jauge!.Score());
                return true;

            case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Lecture:
                TerminerEtape(1.0);
                return true;

            case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Reaction:
                return ValiderReaction();

            case MiniJeuEtapeType.Examens:
                return TerminerExamens();

            default:
                return false;
        }
    }

    /// <summary>Indique si le joueur maintient l'action de tension.</summary>
    public void Maintenir(bool actif)
    {
        if (_tension is not null)
        {
            _tension.Maintenue = actif;
        }
    }

    /// <summary>Enregistre une direction de séquence. Vrai si elle était attendue.</summary>
    public bool Direction(string direction)
    {
        if (_sequence is null || _sequence.Terminee)
        {
            return false;
        }

        bool juste = _sequence.Appuyer(direction);
        if (_sequence.Terminee)
        {
            TerminerEtape(_sequence.Score());
        }
        return juste;
    }

    /// <summary>Choisit une option de diagnostic. Vrai si l'index est valide.</summary>
    public bool Choisir(int index)
    {
        MiniJeuEtape? etape = EtapeCourante;
        if (etape is null || etape.Type != MiniJeuEtapeType.Diagnostic || index < 0 || index >= etape.Options.Count)
        {
            return false;
        }

        double score = string.Equals(etape.Options[index], etape.Bonne, StringComparison.Ordinal) ? 1.0 : 0.0;
        TerminerEtape(score);
        return true;
    }

    /// <summary>Ajoute ou retire un examen du budget. Vrai si l'action est permise.</summary>
    public bool BasculerExamen(string examen)
    {
        MiniJeuEtape? etape = EtapeCourante;
        if (etape is null || etape.Type != MiniJeuEtapeType.Examens || !etape.Examens.Contains(examen))
        {
            return false;
        }

        if (_examensChoisis.Remove(examen))
        {
            return true;
        }

        if (_examensChoisis.Count >= etape.Budget)
        {
            return false;
        }

        _examensChoisis.Add(examen);
        return true;
    }

    /// <summary>
    /// Clôt l'étape d'examens. Le score pénalise chaque examen inutile et exige le bon examen.
    /// </summary>
    public bool TerminerExamens()
    {
        MiniJeuEtape? etape = EtapeCourante;
        if (etape is null || etape.Type != MiniJeuEtapeType.Examens)
        {
            return false;
        }

        int bonnes = _examensChoisis.Contains(etape.BonExamen!) ? 1 : 0;
        int inutiles = _examensChoisis.Count - bonnes;
        double score = Math.Clamp(1.0 - 0.34 * inutiles, 0.0, 1.0) * (bonnes > 0 ? 1.0 : 0.4);
        TerminerEtape(score);
        return true;
    }

    /// <summary>Résultat de la partie. Disponible uniquement une fois la partie terminée.</summary>
    public MiniJeuResultat Resultat()
    {
        if (Etat != MiniJeuEtatPartie.Terminee)
        {
            throw new InvalidOperationException("Le résultat n'est disponible qu'en fin de partie.");
        }

        return MiniJeuResultat.Construire(Definition, _scores, _tempsTotal);
    }

    private bool ValiderReaction()
    {
        if (!SignalActif)
        {
            // Action avant le signal : faux départ, l'étape échoue.
            TerminerEtape(0.0);
            return true;
        }

        double delai = _tempsEtape - _instantSignal;
        TerminerEtape(Math.Clamp(1.0 - delai / DelaiReactionMaximal, 0.0, 1.0));
        return true;
    }

    private void DemarrerEtape(int index)
    {
        _index = index;
        _tempsEtape = 0.0;
        _reactionValidee = false;
        _jauge = null;
        _tension = null;
        _sequence = null;
        _examensChoisis.Clear();

        MiniJeuEtape etape = Definition.Etapes[index];
        switch (etape.Type)
        {
            case MiniJeuEtapeType.Precision:
                _jauge = new JaugeOscillante(etape.Jauge!);
                break;

            case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Tension:
                _tension = new JaugeTension(etape.Jauge!, etape.Duree, _aleatoire);
                break;

            case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Reaction:
                double fenetre = Math.Max(0.1, etape.Duree - SignalMinimal - 0.5);
                _instantSignal = SignalMinimal + _aleatoire.NextDouble() * fenetre;
                break;

            case MiniJeuEtapeType.Sequence:
                _sequence = new SequenceGestes(etape.Sequence);
                break;
        }
    }

    private void TerminerEtape(double score)
    {
        MiniJeuEtape etape = Definition.Etapes[_index];
        double scoreBorne = Math.Clamp(score, 0.0, 1.0);
        _scores.Add(new EtapeScore(etape.Id, scoreBorne, scoreBorne >= etape.Seuil, _tempsEtape));

        if (_index + 1 < Definition.Etapes.Count)
        {
            DemarrerEtape(_index + 1);
        }
        else
        {
            _jauge = null;
            _tension = null;
            _sequence = null;
            Etat = MiniJeuEtatPartie.Terminee;
        }
    }
}
