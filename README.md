# Faunix

Application Windows pour trier les vidéos d'une caméra de chasse.

On branche la carte SD, Faunix copie les vidéos dans `A trier` et les renomme avec leur date de
prise de vue (`AAAA-MM-JJ_DSCF0001.AVI`). Il les montre ensuite une par une : une touche, et la vidéo
part dans le dossier de l'animal, ou à la corbeille quand il n'y a rien dessus. Il sait aussi
parcourir les dossiers, corriger les noms mal datés et exporter une vidéo, ou un passage, en MP4.

![L'écran Trier : la vidéo en grand, la file « A trier » à gauche, les dossiers des animaux à droite](docs/screenshots/trier.png)

Le plan de départ, avec les maquettes, est dans [docs/plan.html](docs/plan.html).

## La date de prise de vue

La date du nom est celle que la caméra a écrite dans la vidéo, au même endroit que l'heure incrustée
en bas de l'image. Les dates des fichiers ne servent pas : la date de création devient celle de la
copie sur le PC, et la date de modification se décale d'une heure au changement d'heure. Aucune
conversion en heure universelle non plus, la caméra n'a pas de fuseau.

Seule une vidéo réenregistrée ailleurs (sans ce bloc de la caméra) prend sa date dans son nom ou,
à défaut, dans la date du fichier. Elle est alors signalée comme incertaine.

## Les trois écrans

**Importer** (Ctrl+1). Faunix surveille la carte et liste les nouvelles vidéos avec le nom qu'elles
auront. Celles déjà copiées (même nom de caméra, même taille) sont écartées. Si l'horloge de la
caméra paraît fausse, on donne la vraie date de la première vidéo : toutes les autres sont
décalées d'autant.

![L'écran Importer : la carte détectée et les vidéos qui vont arriver, avec leur nouveau nom](docs/screenshots/importer.png)

**Trier** (Ctrl+2). Une vidéo à la fois, lancée tout de suite.

| Touche | Action |
| --- | --- |
| 1 à 9, lettres | Classer dans le dossier qui porte cette touche |
| Suppr | Rien dessus : à la corbeille, sans confirmation |
| Espace ou ↓ / ↑ | Suivante / précédente |
| Ctrl+Z | Annuler (corbeille comprise) |
| P | Lecture / pause |
| ← → · Maj+← → | 5 s en arrière / en avant · image par image |
| − + | Vitesse |
| B, C, G (Maj pour baisser) | Luminosité, contraste, ombres |
| X · R | Réglage suivant (Nuit, Nuit+) · image d'origine |
| I · O | Début et fin du passage à exporter |
| Ctrl+E · Ctrl+S | Exporter en MP4 · enregistrer l'image affichée |
| N | Nouveau dossier |

Les réglages d'image se remettent à zéro à chaque vidéo, sauf si l'épingle (« Garder ces réglages ») est enfoncée.

**Explorer** (Ctrl+3). Toutes les vidéos, rangées par mois, avec recherche (Ctrl+F) et filtre par
période. On sélectionne une ou plusieurs vidéos pour les déplacer, les exporter ou les mettre à la
corbeille. « Réparer les noms » propose de renommer les vidéos datées de la veille par l'ancien
outil et celles qui n'ont pas de date.

![L'écran Explorer : les vidéos par mois, l'aperçu de la vidéo choisie à droite](docs/screenshots/explorer.png)

**Exporter** (Ctrl+E, depuis Trier ou Explorer). La vidéo entière ou le passage marqué avec I et O,
en 1080p pour garder ou en 720p pour envoyer. Si les réglages d'image ont été modifiés (luminosité, contraste,
ombres), l'export peut les garder.

![La fenêtre d'export en MP4](docs/screenshots/export.png)

## Ce que Faunix ne fait jamais

- Écraser un fichier : un nom déjà pris devient `nom (2).ext`.
- Supprimer pour de bon : la corbeille de Windows, et Ctrl+Z tant que l'application est ouverte.
- Écrire autre chose que les vidéos dans le dossier des caméras. Réglages, journal et miniatures sont
  dans `%LOCALAPPDATA%\Faunix`.

## Installer

Il faut ffmpeg pour les miniatures et l'export. Pour construire une version autonome (sans .NET à
installer) dans `dist\Faunix` :

```powershell
.\dev\publish.ps1 -Ffmpeg 'C:\chemin\vers\ffmpeg.exe'
```

Puis l'installer pour l'utilisateur courant, avec un raccourci dans le menu Démarrer :

```powershell
.\dev\install.ps1
```

Le script copie `dist\Faunix` dans `%LOCALAPPDATA%\Programs\Faunix`. Pour une mise à jour,
fermer Faunix puis relancer le script. `.\dev\install.ps1 -Uninstall` retire le programme et le
raccourci ; les réglages restent dans `%LOCALAPPDATA%\Faunix`. Faunix s'appelait Guettor jusqu'au
13/12/2026 : au premier lancement il reprend les réglages de `%LOCALAPPDATA%\Guettor`, et le script
retire l'ancienne installation et son raccourci. On peut aussi copier `dist\Faunix`
où l'on veut et lancer `Faunix.exe`.

Au premier lancement, choisir le dossier des vidéos et celui de la carte dans les réglages (roue
dentée).

## Développer

.NET 10, WPF, LibVLCSharp. Voir [AGENTS.md](AGENTS.md).

```powershell
dotnet build Faunix.slnx
dotnet test Faunix.slnx
```

`FAUNIX_DATA` remplace le dossier des réglages, pour tester sur une copie de la bibliothèque.

## Licence

[MIT](LICENSE). La lecture vidéo passe par [LibVLCSharp](https://github.com/videolan/libvlcsharp) et
LibVLC (LGPL-2.1 ou ultérieure), l'interface par CommunityToolkit.Mvvm (MIT), tous récupérés par
NuGet. ffmpeg n'est pas dans le dépôt : `dev\publish.ps1` copie celui qu'on lui indique dans
`dist\Faunix`, et une version publiée qui l'inclut suit aussi sa licence (LGPL ou GPL selon la
version de ffmpeg). Le détail est dans [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), copié avec
la licence dans chaque version publiée.
