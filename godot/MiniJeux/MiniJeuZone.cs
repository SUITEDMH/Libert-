using System;
using Godot;
using Libert.MiniJeux;
using Libert.MiniJeux.Regles;

namespace Libert.Host.MiniJeuxUi;

/// <summary>Zone de dessin des jauges : elle lit l'état du moteur, sans règle propre.</summary>
internal sealed partial class MiniJeuZone : Control
{
    private static readonly Color Piste = new(0.16f, 0.11f, 0.07f, 1f);
    private static readonly Color ZoneVerte = new(0.42f, 0.72f, 0.42f, 0.85f);
    private static readonly Color Curseur = new(0.95f, 0.68f, 0.28f, 1f);
    private static readonly Color Texte = new(0.95f, 0.9f, 0.8f, 1f);

    private readonly MiniJeuxOverlay _ecran;

    public MiniJeuZone(MiniJeuxOverlay ecran)
    {
        _ecran = ecran;
    }

    public override void _Draw()
    {
        MiniJeuPartie? partie = _ecran.PartieEnCours;
        Vector2 taille = Size;
        if (partie?.EtapeCourante is not { } etape || taille.X < 50f)
        {
            return;
        }

        float marge = taille.X * 0.05f;
        float largeur = taille.X - 2f * marge;
        float milieu = taille.Y * 0.5f;
        var police = ThemeDB.FallbackFont;

        switch (etape.Type)
        {
            case MiniJeuEtapeType.Precision when partie.Jauge is { } jauge:
                DessinerPiste(jauge.Parametres, jauge.Position, marge, largeur, milieu);
                break;

            case MiniJeuEtapeType.Observation when partie.Tension is { } tension:
                DessinerPiste(tension.Zone, tension.Marqueur, marge, largeur, milieu);
                DrawRect(new Rect2(marge, taille.Y - 14f, largeur, 8f), Piste, true);
                DrawRect(new Rect2(marge, taille.Y - 14f, largeur * (float)Math.Clamp(tension.Temps / tension.Duree, 0.0, 1.0), 8f), Curseur, true);
                break;

            case MiniJeuEtapeType.Observation when etape.Mode == MiniJeuObservationMode.Reaction:
                string message = partie.SignalActif ? "MAINTENANT" : "Attendez le signal…";
                DrawString(police, new Vector2(marge, milieu), message, HorizontalAlignment.Left, -1, 30, Texte);
                if (partie.SignalActif)
                {
                    DrawCircle(new Vector2(taille.X * 0.5f, milieu + 20f), 26f, Curseur);
                }
                break;

            case MiniJeuEtapeType.Sequence when partie.Sequence is { } sequence:
                DessinerSequence(sequence, marge, milieu, police);
                break;
        }
    }

    private void DessinerPiste(JaugeParametres zone, double position, float marge, float largeur, float milieu)
    {
        DrawRect(new Rect2(marge, milieu - 14f, largeur, 28f), Piste, true);
        float debut = marge + (float)(zone.Centre - zone.Largeur / 2.0) * largeur;
        DrawRect(new Rect2(debut, milieu - 14f, (float)zone.Largeur * largeur, 28f), ZoneVerte, true);
        float x = marge + (float)Math.Clamp(position, 0.0, 1.0) * largeur;
        DrawLine(new Vector2(x, milieu - 24f), new Vector2(x, milieu + 24f), Curseur, 4f);
        DrawRect(new Rect2(marge, milieu - 14f, largeur, 28f), new Color(0.85f, 0.78f, 0.61f), false, 2f);
    }

    private void DessinerSequence(SequenceGestes sequence, float marge, float milieu, Font police)
    {
        float x = marge;
        for (int i = 0; i < sequence.Cible.Count; i++)
        {
            Color couleur = i < sequence.Index ? new Color(0.55f, 0.8f, 0.55f)
                : i == sequence.Index ? Curseur : new Color(0.7f, 0.65f, 0.55f);
            string mot = sequence.Cible[i];
            DrawString(police, new Vector2(x, milieu), mot, HorizontalAlignment.Left, -1, 22, couleur);
            x += 120f;
        }
    }
}
