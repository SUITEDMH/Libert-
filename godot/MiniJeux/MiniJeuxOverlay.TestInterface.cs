using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Libert.MiniJeux;

namespace Libert.Host.MiniJeuxUi;

/// <summary>
/// Test d'interface : joue chaque fiche jouable à travers l'écran réel, comme un joueur. Le menu,
/// le clavier et la souris passent par les mêmes événements d'entrée qu'un vrai joueur. Les
/// diagnostics et les examens se jouent à la souris, car ce sont des boutons.
/// Le test est déclenché par --minijeux-test-interface. Il quitte avec 0 si tout réussit.
/// </summary>
public partial class MiniJeuxOverlay
{
    public const string ArgumentTestInterface = "--minijeux-test-interface";

    private const int ImagesMaximalesParPartie = 60 * 240;

    /// <summary>Lance le test d'interface (appelé de manière différée, une fois la scène prête).</summary>
    public void LancerTestInterface()
    {
        _ = ExecuterTestInterface();
    }

    private async Task ExecuterTestInterface()
    {
        int verifications = 0;
        int echecs = 0;

        void Verifier(bool condition, string message)
        {
            verifications++;
            if (!condition)
            {
                echecs++;
                GD.PrintErr("[MINIJEUX-UI] ECHEC : " + message);
            }
        }

        await Images(3);
        Verifier(await PasserAccueil(), "le panneau d'emplacement ne se ferme pas après « Nouvelle partie »");

        ToucherUne(Key.F9);
        await Images(2);
        Verifier(EstOuvert, "F9 n'ouvre pas l'écran des mini-jeux");

        // Régression : l'écran doit couvrir la fenêtre, sinon le panneau est hors écran.
        Verifier(Size == GetViewportRect().Size, $"écran de {Size} au lieu de {GetViewportRect().Size}");

        foreach (MiniJeuDefinition definition in _definitions.Where(d => d.Jouable))
        {
            Ouvrir();
            await Images(2);

            Button? bouton = _menu.GetChildren().OfType<Button>()
                .FirstOrDefault(b => b.Text.StartsWith(definition.Nom, System.StringComparison.Ordinal));
            Verifier(bouton is not null && !bouton.Disabled, $"{definition.Id} : bouton du menu absent");
            if (bouton is null)
            {
                continue;
            }

            await CliquerBouton(bouton);
            await Images(2);

            MiniJeuPartie? partie = _partie;
            Verifier(partie is not null && partie.Definition.Id == definition.Id, $"{definition.Id} : la partie ne démarre pas depuis le menu");
            if (partie is null)
            {
                continue;
            }

            bool terminee = await JouerPartie(partie, definition.Id);
            Verifier(terminee, $"{definition.Id} : la partie ne se termine pas à l'écran");
            if (!terminee)
            {
                Fermer();
                continue;
            }

            MiniJeuResultat resultat = partie.Resultat();
            Verifier(resultat.Reussite, $"{definition.Id} : échec avec un joueur parfait ({resultat.Qualite:F1})");
            List<string> ratees = partie.Scores.Where(s => !s.Reussite).Select(s => s.EtapeId).ToList();
            Verifier(ratees.Count == 0, $"{definition.Id} : étape(s) ratée(s) pour un joueur parfait : {string.Join(", ", ratees)}");
            GD.Print($"[MINIJEUX-UI] {definition.Id} : réussite={resultat.Reussite} qualité={resultat.Qualite:F1}");

            // L'écran de résultat est construit à la fin de l'image de jeu : on attend le bouton.
            Button? retour = null;
            for (int image = 0; image < 120 && retour is null; image++)
            {
                await Images(1);
                retour = BoutonParTexte("Retour au menu");
            }
            Verifier(retour is not null, $"{definition.Id} : bouton « Retour au menu » absent");
            if (retour is not null)
            {
                await CliquerBouton(retour);
                await Images(2);
            }
        }

        Fermer();
        Verifier(!EstOuvert, "l'écran ne se ferme pas");

        GD.Print($"[MINIJEUX-UI] {verifications - echecs}/{verifications} vérifications réussies");
        GetTree().Quit(echecs == 0 ? 0 : 1);
    }

    /// <summary>
    /// Le jeu attend un emplacement de sauvegarde au démarrage, et le panneau recouvre tout l'écran.
    /// Le joueur choisit « Nouvelle partie » ; le test fait de même.
    /// </summary>
    private async Task<bool> PasserAccueil()
    {
        bool clique = false;
        for (int image = 0; image < 60 * 60; image++)
        {
            Button? nouvelle = TrouverBoutonVisible(GetTree().Root, "Nouvelle partie");
            if (nouvelle is not null)
            {
                await CliquerBouton(nouvelle);
                clique = true;
            }
            else if (clique)
            {
                return true;
            }
            else
            {
                await Images(1);
            }
        }

        return false;
    }

    private static Button? TrouverBoutonVisible(Node racine, string texte)
    {
        if (racine is Button bouton && bouton.Text == texte && bouton.IsVisibleInTree())
        {
            return bouton;
        }

        foreach (Node enfant in racine.GetChildren())
        {
            Button? trouve = TrouverBoutonVisible(enfant, texte);
            if (trouve is not null)
            {
                return trouve;
            }
        }

        return null;
    }

    /// <summary>Joue une partie à travers les entrées, image par image. Renvoie vrai si elle se termine.</summary>
    private async Task<bool> JouerPartie(MiniJeuPartie partie, string id)
    {
        int dernierIndex = -2;
        bool envoye = false;
        bool tenu = false;

        for (int image = 0; image < ImagesMaximalesParPartie && partie.Etat == MiniJeuEtatPartie.EnCours; image++)
        {
            await Images(1);
            if (partie.Etat != MiniJeuEtatPartie.EnCours)
            {
                break;
            }

            MiniJeuEtape? etape = partie.EtapeCourante;
            if (etape is null)
            {
                break;
            }

            if (partie.IndexEtape != dernierIndex)
            {
                dernierIndex = partie.IndexEtape;
                envoye = false;
                if (tenu)
                {
                    EnvoyerTouche(Key.Space, false);
                    tenu = false;
                }
            }

            switch (etape.Type)
            {
                case MiniJeuEtapeType.Preparation:
                    if (!envoye)
                    {
                        ToucherUne(Key.Space);
                        envoye = true;
                    }

                    break;

                case MiniJeuEtapeType.Precision:
                    if (!envoye && partie.Jauge is { } jauge && jauge.Score() >= 0.99)
                    {
                        ToucherUne(Key.Space);
                        envoye = true;
                    }

                    break;

                case MiniJeuEtapeType.Sequence:
                    if (partie.Sequence is { Terminee: false } sequence)
                    {
                        ToucherUne(ToucheDirection(sequence.Cible[sequence.Index]));
                    }

                    break;

                case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Lecture:
                    if (!envoye)
                    {
                        ToucherUne(Key.Space);
                        envoye = true;
                    }

                    break;

                case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Reaction:
                    if (!envoye && partie.SignalActif)
                    {
                        ToucherUne(Key.Space);
                        envoye = true;
                    }

                    break;

                case MiniJeuEtapeType.Observation:
                    bool vouluTenu = partie.Tension is { Terminee: false } tension && tension.Marqueur < etape.Jauge!.Centre;
                    if (vouluTenu != tenu)
                    {
                        EnvoyerTouche(Key.Space, vouluTenu);
                        tenu = vouluTenu;
                    }

                    break;

                case MiniJeuEtapeType.Diagnostic:
                    if (!envoye)
                    {
                        int bonne = etape.Options.ToList().IndexOf(etape.Bonne!);
                        Button? choix = BoutonParTexte($"{bonne + 1}. {etape.Options[bonne]}");
                        if (choix is not null)
                        {
                            await CliquerBouton(choix);
                        }

                        envoye = true;
                    }

                    break;

                case MiniJeuEtapeType.Examens:
                    if (!envoye)
                    {
                        int bon = etape.Examens.ToList().IndexOf(etape.BonExamen!);
                        Button? examen = BoutonParTexte($"{bon + 1}. {etape.BonExamen}");
                        if (examen is not null)
                        {
                            await CliquerBouton(examen);
                            await Images(1);
                        }

                        Button? valider = BoutonParTexte("Valider les examens");
                        if (valider is not null)
                        {
                            await CliquerBouton(valider);
                        }

                        envoye = true;
                    }

                    break;
            }
        }

        if (tenu)
        {
            EnvoyerTouche(Key.Space, false);
        }

        return partie.Etat == MiniJeuEtatPartie.Terminee;
    }

    private Button? BoutonParTexte(string texte) =>
        _choix.GetChildren().OfType<Button>().FirstOrDefault(b => b.Text == texte);

    private static Key ToucheDirection(string direction) => direction switch
    {
        "gauche" => Key.Left,
        "haut" => Key.Up,
        "droite" => Key.Right,
        "bas" => Key.Down,
        _ => throw new System.ArgumentOutOfRangeException(nameof(direction)),
    };

    private void ToucherUne(Key touche)
    {
        EnvoyerTouche(touche, true);
        EnvoyerTouche(touche, false);
    }

    private void EnvoyerTouche(Key touche, bool appuyee)
    {
        GetViewport().PushInput(new InputEventKey
        {
            Keycode = touche,
            PhysicalKeycode = touche,
            Pressed = appuyee,
            Echo = false,
        });
    }

    /// <summary>
    /// Clic à la souris sur le centre du bouton : appui, une image, relâche. Le relâché doit suivre
    /// l'appui dans une image distincte. Pas de mouvement de souris préalable : il casse l'appui.
    /// </summary>
    private async Task CliquerBouton(Button bouton)
    {
        Vector2 centre = bouton.GetGlobalRect().GetCenter();
        await Images(1);
        GetViewport().PushInput(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true,
            Position = centre, GlobalPosition = centre,
        });
        await Images(1);
        GetViewport().PushInput(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left, ButtonMask = default, Pressed = false,
            Position = centre, GlobalPosition = centre,
        });
        await Images(1);
    }

    private async Task Images(int nombre)
    {
        for (int i = 0; i < nombre; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}
