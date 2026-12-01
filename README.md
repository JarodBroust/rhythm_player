# Rhythm Player

Application Windows qui joue à ta place aux jeux de rythme à 4 flèches (style Friday Night Funkin'), comme
« Le concert de Teto » de la page d'exemple. Elle regarde l'écran, voit arriver les flèches et appuie sur
← ↓ ↑ → (ou D F J K) au moment où chaque flèche passe sur sa cible.

## Lancer

`RhythmPlayer-app\RhythmPlayer.exe` (il faut le runtime .NET 10 Desktop, déjà présent avec le SDK .NET 10).

## Utilisation

1. Ouvre le jeu et lance (ou mets en pause) une chanson pour que les 4 cibles soient visibles.
   Ne déplace plus la fenêtre du jeu ensuite, et ne change pas son zoom.
2. Dans Rhythm Player, clique **« 1. Étalonner les cibles »**. L'écran se fige : trace un rectangle qui
   entoure **exactement** les 4 cibles (bord gauche de ←, bord droit de →, haut et bas des cibles).
   Les couleurs des 4 couloirs sont apprises à ce moment-là.
3. Reviens dans le jeu, lance la chanson et appuie sur **F8** (raccourci global) pour démarrer le bot.
   F8 à nouveau pour l'arrêter.

Les réglages sont gardés dans `%APPDATA%\RhythmPlayer\settings.json`.

### Réglages

| Réglage | À quoi ça sert |
|---|---|
| Touches envoyées | Flèches ← ↓ ↑ → ou D F J K (le concert de Teto accepte les deux). |
| Sens de défilement | Notes qui montent vers des cibles en haut (Teto) ou qui descendent vers des cibles en bas. |
| Avance (ms) | Compense le retard d'affichage. Le jeu dit « BIEN » au lieu de « PARFAIT » ? Augmente si tu appuies en retard, baisse si tu appuies en avance. 14 par défaut. |
| Durée d'appui | Temps pendant lequel chaque touche reste enfoncée. |
| Longueur de zone | Hauteur lue sous les cibles (en tailles de cible). À réduire si la fenêtre du jeu est petite. |
| Fenêtre du jeu | Sécurité : n'appuie que si le titre de la fenêtre active contient ce texte (ex. `Firefox`). Vide = toute fenêtre sauf Rhythm Player. |
| Ignorer les couleurs | À cocher seulement si les flèches n'ont pas la couleur de leur cible. |

L'aperçu à droite montre la zone lue : un cadre **vert** = une flèche repérée et suivie.

## Comment ça marche

- Capture d'écran rapide (GDI, ~175 images/s) d'une bande sous les cibles.
- Une flèche est repérée par son **bord** : un contour sombre suivi de la couleur du couloir. Un **modèle du décor**
  (médiane des 3 dernières secondes) efface le fond de scène, même quand il a la couleur d'une flèche.
- Chaque flèche est suivie d'image en image. Le bot mesure sa vitesse et calcule à la milliseconde le moment où
  son centre passera sur le centre de la cible, puis envoie la touche avec `SendInput` (vrai appui clavier).

## Simulateur (pour tester sans le vrai site)

`simulateur/` reproduit le concert de Teto (mêmes images, même géométrie, même jugement) :

```powershell
node simulateur\server.js
```

puis ouvre http://localhost:8642/ (paramètres : `?speed=0.5&bpm=150&len=40&seed=3&flip=1`).
Le port et le dossier des images se règlent dans `.env` (copie `.env.example`).
Résultats mesurés avec le bot : 100 % des notes en « PARFAIT », aucun appui dans le vide, y compris à
vitesse 0,5 / 150 BPM et en défilement inversé.

Mode test sans interface :
`RhythmPlayer.exe --headless --rect x,y,l,h --seconds 45 [--filter Titre] [--latency 14] [--down] [--log f.txt] [--dump dossier]`
