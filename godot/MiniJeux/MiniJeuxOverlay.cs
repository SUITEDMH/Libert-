using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Libert.MiniJeux;

namespace Libert.Host.MiniJeuxUi;

/// <summary>
/// Écran des mini-jeux, ouvert et fermé avec F9. Il ne fait que présenter le moteur
/// <see cref="MiniJeuPartie"/> : les règles vivent dans src/Libert.MiniJeux.
/// Pendant qu'il est ouvert, la simulation et les déplacements du monde sont figés.
/// </summary>
public partial class MiniJeuxOverlay : Control
{
    public const string DossierContenu = "res://content/minijeux";
    public const string ArgumentTest = "--minijeux-test";

    private static readonly Color Fond = new(0.08f, 0.07f, 0.06f, 0.94f);
    private static readonly Color Piste = new(0.16f, 0.11f, 0.07f, 1f);
    private static readonly Color ZoneVerte = new(0.42f, 0.72f, 0.42f, 0.85f);
    private static readonly Color Curseur = new(0.95f, 0.68f, 0.28f, 1f);
    private static readonly Color Texte = new(0.95f, 0.9f, 0.8f, 1f);

    /// <summary>Vrai quand l'écran est ouvert : l'hôte suspend alors la simulation et les déplacements.</summary>
    public static bool EstOuvert { get; private set; }

    private readonly List<MiniJeuDefinition> _definitions = new();
    private readonly List<string> _erreursContenu = new();
    private readonly HashSet<string> _maintiens = new();
    private VBoxContainer _menu = null!;
    private VBoxContainer _corps = null!;
    private Label _titre = null!;
    private Label _instruction = null!;
    private Label _statut = null!;
    private Control _zone = null!;
    private VBoxContainer _choix = null!;
    private MiniJeuPartie? _partie;
    private int _indexAffiche = -2;
    private bool _testEnCours;
    private Random _aleatoire = new();

    public IReadOnlyList<MiniJeuDefinition> Definitions => _definitions;

    public IReadOnlyList<string> ErreursContenu => _erreursContenu;

    public MiniJeuPartie? PartieEnCours => _partie;

    public override void _Ready()
    {
        // Plein cadre : ancres ET offsets à zéro. Un simple SetAnchorsPreset laissait l'écran à 0×0
        // dans la scène principale (offsets -1280/-720), et le panneau sortait de la fenêtre.
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        ChargerContenu();
        Construire();
        Fermer();

        if (OS.GetCmdlineUserArgs().Contains(ArgumentTest))
        {
            CallDeferred(nameof(LancerTestHeadless));
        }

        if (OS.GetCmdlineUserArgs().Contains(ArgumentTestInterface))
        {
            CallDeferred(nameof(LancerTestInterface));
        }
    }

    public override void _Input(InputEvent evenement)
    {
        if (evenement is InputEventKey touche && touche.Pressed && !touche.Echo && touche.Keycode == Key.F9)
        {
            if (EstOuvert) Fermer(); else Ouvrir();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (!EstOuvert || _testEnCours)
        {
            return;
        }

        if (evenement is InputEventKey clavier && clavier.Keycode == Key.Escape && clavier.Pressed && !clavier.Echo)
        {
            if (_partie is null) Fermer(); else RetourMenu();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_partie is null)
        {
            return;
        }

        if (evenement is InputEventKey touchePartie && !touchePartie.Echo)
        {
            TraiterTouche(touchePartie);
            GetViewport().SetInputAsHandled();
        }
        else if (evenement is InputEventMouseButton souris && souris.ButtonIndex == MouseButton.Left)
        {
            // Un clic sur un bouton de choix (diagnostic, examens) appartient à ce bouton : on le laisse
            // passer à l'interface. Consommé ici, il ne l'atteignait jamais, et l'étape expirait à 0.
            if (SurBoutonDeChoix(souris.GlobalPosition))
            {
                return;
            }

            TraiterClic(souris);
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (!EstOuvert || _partie is null)
        {
            return;
        }

        if (_partie.Etat == MiniJeuEtatPartie.EnCours)
        {
            _partie.Avancer(delta);
            RafraichirEtape();
            _zone.QueueRedraw();
            _statut.Text = $"Temps : {_partie.TempsTotal:F1} s   Étape {_partie.IndexEtape + 1}/{_partie.Definition.Etapes.Count}";
        }

        // Une dernière étape peut finir par une entrée (clic, touche) hors de cette boucle :
        // le résultat doit s'afficher dans les deux cas. AfficherResultat vide _partie, donc une seule fois.
        if (_partie.Etat == MiniJeuEtatPartie.Terminee)
        {
            AfficherResultat();
        }
    }

    /// <summary>Ouvre l'écran sur le menu des mini-jeux.</summary>
    public void Ouvrir()
    {
        EstOuvert = true;
        Visible = true;
        SetProcess(true);
        MouseFilter = MouseFilterEnum.Stop;
        if (_partie is null) AfficherMenu();
    }

    /// <summary>Ferme l'écran et rend la main au monde.</summary>
    public void Fermer()
    {
        EstOuvert = false;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        _partie = null;
        _maintiens.Clear();
    }

    /// <summary>Lance une partie sur la fiche donnée. La graine rend le déroulé reproductible.</summary>
    public void DemarrerPartie(string id, int graine)
    {
        MiniJeuDefinition definition = _definitions.FirstOrDefault(d => d.Id == id)
            ?? throw new InvalidOperationException($"Mini-jeu inconnu : {id}");

        _aleatoire = new Random(graine);
        _partie = new MiniJeuPartie(definition, _aleatoire);
        _partie.Demarrer();
        _indexAffiche = -2;
        _maintiens.Clear();
        AfficherCorps();
        RafraichirEtape();
    }

    private void ChargerContenu()
    {
        string[] fichiers = DirAccess.GetFilesAt(DossierContenu);
        if (fichiers.Length == 0)
        {
            _erreursContenu.Add($"Aucune fiche dans {DossierContenu}.");
            return;
        }

        foreach (string fichier in fichiers.OrderBy(f => f, StringComparer.Ordinal))
        {
            if (!fichier.EndsWith(".json", StringComparison.Ordinal))
            {
                continue;
            }

            string chemin = DossierContenu + "/" + fichier;
            try
            {
                _definitions.Add(MiniJeuLecteur.Lire(Godot.FileAccess.GetFileAsString(chemin)));
            }
            catch (MiniJeuContenuException erreur)
            {
                _erreursContenu.Add($"{fichier} : {erreur.Message}");
                GD.PushWarning($"[MiniJeux] {fichier} refusé : {erreur.Message}");
            }
        }
    }

    private void Construire()
    {
        var panneau = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -460f, OffsetRight = 460f, OffsetTop = -300f, OffsetBottom = 300f,
        };
        panneau.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Fond });
        AddChild(panneau);

        var marge = new MarginContainer();
        foreach (string cote in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
        {
            marge.AddThemeConstantOverride(cote, 24);
        }
        panneau.AddChild(marge);

        var colonne = new VBoxContainer();
        colonne.AddThemeConstantOverride("separation", 12);
        marge.AddChild(colonne);

        _titre = Etiquette(26);
        colonne.AddChild(_titre);

        _menu = new VBoxContainer();
        _menu.AddThemeConstantOverride("separation", 6);
        colonne.AddChild(_menu);

        _corps = new VBoxContainer();
        _corps.AddThemeConstantOverride("separation", 10);
        _corps.Visible = false;
        colonne.AddChild(_corps);

        _instruction = Etiquette(18);
        _instruction.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _corps.AddChild(_instruction);

        _zone = new MiniJeuZone(this) { CustomMinimumSize = new Vector2(860f, 120f), MouseFilter = MouseFilterEnum.Ignore };
        _corps.AddChild(_zone);

        _choix = new VBoxContainer();
        _choix.AddThemeConstantOverride("separation", 4);
        _corps.AddChild(_choix);

        _statut = Etiquette(16);
        colonne.AddChild(_statut);

        var aide = Etiquette(14);
        aide.Text = "F9 ferme l'écran · Échap revient au menu · Espace ou clic valide · flèches ou WASD pour les séquences · chiffres pour choisir";
        aide.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        colonne.AddChild(aide);
    }

    private static Label Etiquette(int taille)
    {
        var etiquette = new Label();
        etiquette.AddThemeColorOverride("font_color", Texte);
        etiquette.AddThemeFontSizeOverride("font_size", taille);
        return etiquette;
    }

    private void AfficherMenu()
    {
        _titre.Text = "Mini-jeux (F9)";
        _corps.Visible = false;
        Vider(_menu);
        _statut.Text = _erreursContenu.Count == 0
            ? $"{_definitions.Count(d => d.Jouable)} mini-jeux jouables sur {_definitions.Count} fiches."
            : $"{_erreursContenu.Count} fiche(s) refusée(s) : voir la console.";

        foreach (MiniJeuDefinition definition in _definitions)
        {
            Button bouton = new()
            {
                Text = definition.Jouable ? $"{definition.Nom}  ({definition.Categorie})" : $"{definition.Nom}  (3D, bientôt)",
                Disabled = !definition.Jouable,
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0f, 36f),
            };
            string id = definition.Id;
            bouton.Pressed += () => DemarrerPartie(id, _aleatoire.Next());
            _menu.AddChild(bouton);
        }
    }

    private void AfficherCorps()
    {
        _menu.Visible = false;
        _corps.Visible = true;
        Vider(_menu);
    }

    private void RafraichirEtape()
    {
        if (_partie is null)
        {
            return;
        }

        if (_partie.Etat == MiniJeuEtatPartie.Terminee)
        {
            return;
        }

        MiniJeuEtape etape = _partie.EtapeCourante!;
        _titre.Text = $"{_partie.Definition.Nom} : {etape.Titre}";
        _instruction.Text = etape.Instruction;
        if (_indexAffiche == _partie.IndexEtape)
        {
            return;
        }

        _indexAffiche = _partie.IndexEtape;
        _maintiens.Clear();
        Vider(_choix);
        if (etape.Type == MiniJeuEtapeType.Diagnostic)
        {
            for (int i = 0; i < etape.Options.Count; i++)
            {
                int index = i;
                AjouterBouton(_choix, $"{i + 1}. {etape.Options[i]}", () => _partie?.Choisir(index));
            }
        }
        else if (etape.Type == MiniJeuEtapeType.Examens)
        {
            for (int i = 0; i < etape.Examens.Count; i++)
            {
                string examen = etape.Examens[i];
                AjouterBouton(_choix, $"{i + 1}. {examen}", () => _partie?.BasculerExamen(examen));
            }
            AjouterBouton(_choix, "Valider les examens", () => _partie?.TerminerExamens());
        }
        else if (etape.Type == MiniJeuEtapeType.Observation && etape.Informations.Count > 0)
        {
            _instruction.Text = etape.Instruction + "\n" + string.Join(" · ", etape.Informations);
        }
    }

    private void AfficherResultat()
    {
        MiniJeuResultat resultat = _partie!.Resultat();
        Vider(_choix);
        _titre.Text = resultat.Reussite ? "Réussite" : "À retravailler";
        _instruction.Text = $"{resultat.Nom} : qualité {resultat.Qualite:F0}/100. {resultat.Commentaire}";
        _statut.Text = $"Fatigue {resultat.Fatigue:F1} · Réputation {resultat.Reputation:F1} · Revenus {resultat.Revenus:F1}"
            + (resultat.Objets.Count > 0 ? " · Objet : " + string.Join(", ", resultat.Objets) : string.Empty);
        AjouterBouton(_choix, "Retour au menu", RetourMenu);
        _partie = null;
        _corps.Visible = true;
    }

    private void RetourMenu()
    {
        _partie = null;
        _maintiens.Clear();
        _indexAffiche = -2;
        Vider(_choix);
        AfficherMenu();
        _menu.Visible = true;
    }

    private void TraiterTouche(InputEventKey touche)
    {
        MiniJeuEtape? etape = _partie!.EtapeCourante;
        if (etape is null)
        {
            return;
        }

        if (touche.Keycode is Key.Space or Key.Enter or Key.KpEnter)
        {
            if (touche.Pressed && etape.Type == MiniJeuEtapeType.Observation && etape.Mode == MiniJeuObservationMode.Tension)
            {
                _partie.Maintenir(true);
            }
            else if (!touche.Pressed && etape.Mode == MiniJeuObservationMode.Tension)
            {
                _partie.Maintenir(false);
            }
            else if (touche.Pressed)
            {
                _partie.Valider();
            }
            return;
        }

        if (!touche.Pressed)
        {
            return;
        }

        string? direction = touche.Keycode switch
        {
            Key.Left or Key.A or Key.Q => "gauche",
            Key.Up or Key.W or Key.Z => "haut",
            Key.Right or Key.D => "droite",
            Key.Down or Key.S => "bas",
            _ => null,
        };
        if (direction is not null)
        {
            _partie.Direction(direction);
            return;
        }

        int chiffre = touche.Keycode switch
        {
            >= Key.Key1 and <= Key.Key9 => (int)touche.Keycode - (int)Key.Key1,
            _ => -1,
        };
        if (chiffre < 0)
        {
            return;
        }

        if (etape.Type == MiniJeuEtapeType.Diagnostic)
        {
            _partie.Choisir(chiffre);
        }
        else if (etape.Type == MiniJeuEtapeType.Examens && chiffre < etape.Examens.Count)
        {
            _partie.BasculerExamen(etape.Examens[chiffre]);
        }
    }

    private bool SurBoutonDeChoix(Vector2 position) =>
        _choix.GetChildren().OfType<Button>().Any(bouton => bouton.IsVisibleInTree() && bouton.GetGlobalRect().HasPoint(position));

    private void TraiterClic(InputEventMouseButton souris)
    {
        MiniJeuEtape? etape = _partie!.EtapeCourante;
        if (etape is null)
        {
            return;
        }

        if (etape.Type == MiniJeuEtapeType.Observation && etape.Mode == MiniJeuObservationMode.Tension)
        {
            _partie.Maintenir(souris.Pressed);
        }
        else if (souris.Pressed)
        {
            _partie.Valider();
        }
    }

    private static void Vider(Node conteneur)
    {
        foreach (Node enfant in conteneur.GetChildren())
        {
            enfant.QueueFree();
        }
    }

    private static void AjouterBouton(Node conteneur, string texte, Action action)
    {
        var bouton = new Button { Text = texte, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0f, 30f) };
        bouton.Pressed += () => action();
        conteneur.AddChild(bouton);
    }

    /// <summary>
    /// Test headless : joue chaque fiche jouable avec le joueur scripté, à travers le même chargement
    /// de contenu que l'écran, puis quitte avec un code de sortie (0 = tout réussi).
    /// </summary>
    public void LancerTestHeadless()
    {
        _testEnCours = true;
        int verifications = 0;
        int echecs = 0;

        void Verifier(bool condition, string message)
        {
            verifications++;
            if (!condition)
            {
                echecs++;
                GD.PrintErr("[MINIJEUX] ECHEC : " + message);
            }
        }

        Verifier(_erreursContenu.Count == 0, "fiches refusées : " + string.Join(" | ", _erreursContenu));
        Verifier(_definitions.Count == 12, $"12 fiches attendues, {_definitions.Count} lues");

        foreach (MiniJeuDefinition definition in _definitions.Where(d => d.Jouable))
        {
            MiniJeuResultat resultat = MiniJeuJoueurAutomatique.JouerParfaitement(definition, new Random(2027));
            Verifier(resultat.Reussite, $"{definition.Id} perdu avec un joueur parfait ({resultat.Qualite:F1})");
            GD.Print($"[MINIJEUX] {definition.Id} : réussite={resultat.Reussite} qualité={resultat.Qualite:F1}");
        }

        MiniJeuDefinition? nonJouable = _definitions.FirstOrDefault(d => !d.Jouable);
        if (nonJouable is not null)
        {
            bool refuse = false;
            try
            {
                _ = new MiniJeuPartie(nonJouable, new Random(1));
            }
            catch (InvalidOperationException)
            {
                refuse = true;
            }
            Verifier(refuse, $"{nonJouable.Id} aurait dû être refusé");
        }

        // Parcours de l'écran réel : ouverture, démarrage, quelques images, fermeture.
        Ouvrir();
        DemarrerPartie("fabrication_cuisine", 7);
        Verifier(_partie is not null && _partie.Etat == MiniJeuEtatPartie.EnCours, "la partie ne démarre pas à l'écran");
        Verifier(EstOuvert, "l'écran ne s'ouvre pas");
        Fermer();
        Verifier(!EstOuvert && !Visible, "l'écran ne se ferme pas");

        GD.Print($"[MINIJEUX] {verifications - echecs}/{verifications} vérifications réussies");
        GetTree().Quit(echecs == 0 ? 0 : 1);
    }
}
