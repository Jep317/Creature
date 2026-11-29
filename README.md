# Creature

Jeu de composition de comportements : le joueur compose l'intelligence d'une créature,
lance la simulation et observe. Inspiré de Rodney Brooks (comportements parallèles,
inhibition, suppression, modulation).

Unity 6.3 LTS (6000.3.29f1), URP.

## Lancer

1. Ouvrir le projet dans Unity Hub.
2. Appuyer sur Play dans n'importe quelle scène (même vide) : l'arène, la créature et l'interface
   sont créées automatiquement.

Commandes : espace = pause, clic droit + glisser = tourner la caméra, molette = zoom.

Au lancement, la simulation est en pause et la fenêtre « Mes cerveaux » s'ouvre :
reprendre le dernier cerveau, ou en commencer un autre, vide (aucun comportement, ils restent
tous disponibles dans la bibliothèque) ou pré-rempli à partir d'un modèle (Subsomption, Schémas,
Sélection, ou un modèle enregistré). Le bouton « Cerveau : … » de la barre du haut rouvre cette
fenêtre : on peut avoir plusieurs cerveaux, les renommer, en effacer, et revenir à un ancien.
Chaque cerveau est enregistré automatiquement (toutes les 5 s s'il a changé, au changement de
cerveau et en quittant) dans `Sauvegardes/Cerveaux/<id>.json` ; `_actif.txt` note le dernier
utilisé. « Enregistrer comme modèle » (panneau de droite de la vue générale) ajoute le cerveau
aux modèles proposés.

Construire un cerveau sur mesure : dans l'onglet Cerveau de la vue générale, « + Bloc »
(barre du haut de la fenêtre) ouvre la banque de comportements ; « Ajouter » place un bloc.
Pour retirer un comportement du cerveau : clic sur son bloc puis Suppr (ou « Retirer du cerveau »
dans l'inspecteur) ; il reste dans la banque. Suppr sur un câble sélectionné le supprime.

## Banque de comportements

Fournis : Errer, Explorer, Éviter les obstacles, Fuir le danger, Chercher la nourriture,
Se nourrir, Se reposer, Regarder un objet, Examiner, Curiosité, Approcher un individu,
Suivre une cible.

Perceptions qui les servent (en plus de la vision par catégorie, des obstacles, du toucher et
de la proprioception) :
- `interne.fatigue` : monte en marchant (selon la vitesse), redescend à l'arrêt.
- `vision.objet.*` : l'objet visible le plus proche (nourriture, danger ou neutre) ;
  `vision.nouveau.*` : l'objet visible le plus nouveau. `.nouveaute` = 1 − familiarité.
  Un objet devient familier quand la créature le regarde de près (moins de 1,3 m, dans l'axe du
  regard) ; il est lentement oublié.
- `lieu.familiarite` : combien la créature connaît l'endroit où elle est (grille de 1 m de l'arène) ;
  `lieu.inexplore.angle` / `.nouveaute` : direction et nouveauté du lieu proche le moins connu.
- `vision.individu.*`, `toucher.individu` : l'autre individu. **Provisoire** : c'est un passant
  scripté (capsule violette), qui marche au hasard et s'arrête par moments, pas une seconde
  créature avec un cerveau. Son mouvement ne dépend que de la graine : le reset reste exact.

Nœuds ajoutés : « Mémoire de direction » (garde un angle en le corrigeant de la rotation du
corps) et « Prolonger » (reste allumé quelques secondes après son entrée).

## Architecture (P0a)

- `Scripts/Brain` : noyau C# pur, sans Unity. Graphe de nœuds (perception, condition, logique,
  action), comportements en parallèle, liens entre comportements, fusion locale par canal.
- `Resources/Behaviors/*.json` : les comportements préconstruits, en données.
- `Resources/Presets/*.json` : architectures de départ (subsomption, subsomption classique avec
  Éviter, schémas moteurs, sélection d'action), modifiables.
- `Scripts/Simulation` : monde, corps, capteurs, couche motrice, locomotion bipède simplifiée
  (interchangeable), boucle de simulation déterministe.
- `Scripts/UI` : interface provisoire.

### Le cerveau décide, le moteur exécute

```
Capteurs ──► CERVEAU (comportements, liens, sélecteurs, combinateurs)
   ▲              │ intention : direction + vitesse (canal Déplacement)
   │              ▼
   │        MOTEUR : pilote local (LocalSteering) : évitement immédiat, sans carte ni itinéraire
   │              ▼
   │        LOCOMOTION ──► CORPS / physique
   └── compte rendu : moteur.progression, moteur.ecart, moteur.gene, moteur.bloque
```

- Le pilote local compare 11 directions sur ±90° autour de l'intention et garde la plus proche
  qui reste libre (seule mémoire : le côté de contournement, < 1 s). Il ne change jamais le but.
- L'évitement moteur se coupe dans le panneau de gauche (« Système moteur ») ; le réglage est
  enregistré avec le cerveau (`motor.localAvoidance`). Une composition qui contient Éviter les
  obstacles est migrée avec l'évitement moteur coupé : elle fonctionne comme avant.
- Les signaux `moteur.*` sont de simples mesures : aucune réaction n'est pré-câblée, c'est aux
  comportements de décider (persévérer, changer de direction, abandonner).
- Flèches au sol : blanche = intention du cerveau, orange = direction réalisée par le moteur.

## Éditeur graphique (P0b)

Bouton « Vue cerveau » (ou « Graphe » dans le panneau des comportements). Tout s'applique
pendant la simulation, sans redémarrer.

- Onglet d'un comportement : glisser un nœud pour le déplacer ; relier = clic sur le rond de
  sortie (à droite) puis sur une entrée (à gauche) ; clic sur une entrée reliée = la débrancher.
  L'inspecteur à droite permet d'ajouter des nœuds, de régler les valeurs, de choisir le signal
  d'une perception, d'exposer un réglage en curseur et de supprimer un nœud.
- « + Nouveau comportement » crée un comportement vide ; « Faire une variante » crée une copie
  modifiable qui remplace l'original dans la composition.
- Les comportements fournis avec le jeu ne sont jamais modifiés : la première modification crée
  automatiquement une variante (champ `basedOn`) qui les remplace dans la composition courante.
  Une variante ou un comportement créé peut être supprimé (avec confirmation) : la variante est
  remplacée par son original, son fichier enregistré est effacé.
- Onglet Cerveau (vue générale) : un bloc par comportement, avec des prises typées
  (● intensité, ◆ direction, ■ commande). Tirer depuis une sortie (à droite) et relâcher sur :
  une entrée (connexion normale), le **S** d'une entrée (suppression : remplace la valeur reçue),
  le **−** à gauche d'une sortie (inhibition : bloque la sortie), le **↺** du bandeau (reset).
  Les prises compatibles s'allument en vert ; la ligne d'état explique les refus.
  Câbles à angles droits routés automatiquement, filtres par type, sélection d'un bloc ou d'un câble,
  catégories (Survie, Exploration…) sans aucune priorité, panneau « Pourquoi ce mouvement ? ».
- Entrées et sorties d'un comportement : nœuds « Entrée du comportement » / « Sortie du comportement »
  du graphe interne. Une action n'agit sur le corps que par un câble vers la couche motrice
  (posé d'office à la création de l'action).
- Les anciennes compositions sont mises à niveau au chargement (`BrainMigration`), sans changer leur
  fonctionnement. Vérification : menu **Creature > Tester le moteur du cerveau**.
- Enregistrement en JSON dans `Sauvegardes/` à la racine du projet (`Comportements/`,
  `Compositions/`). Un comportement enregistré remplace celui du jeu de même identifiant.
  Les compositions enregistrées apparaissent dans les boutons d'architecture.

Les opérations d'édition (`Scripts/Brain/GraphEditing.cs`) ne modifient que les données ; le
moteur est ensuite reconstruit en gardant l'état interne de ce qui n'a pas changé.

## États internes, activation graduelle, sélecteurs et combinateurs

Extension de l'architecture (rien n'est remplacé). Ces blocs sont dans la banque (« + Bloc »),
mais **aucun cerveau, préréglage ou comportement fourni ne les utilise** : sans eux, tout
fonctionne exactement comme avant.

- **Sensations internes** (Faim, Fatigue, Douleur, Soif) et **états émotionnels** (Stress, Peur,
  Colère, Joie, Curiosité, État libre) : blocs avec jauge (sur 100), sorties « Valeur » (graduelle)
  et « Élevé » (au-dessus d'un seuil), entrée **↑** (influences), **↺** (reset), **−** (inhiber
  une sortie). Dynamique par seconde de simulation : valeur + vitesse + sensibilité × influences,
  puis retour vers le repos ; bornes min / max. Les sensations sont liées au corps : le bloc est la
  faim du corps (repas, effort, blessure restent gérés par le corps), ses réglages sont ceux de
  l'individu. La soif n'a pas encore d'eau dans l'arène.
- **Activation graduelle (pertinence, Maes)** : câble **↑** vers le bandeau d'un comportement.
  Sans câble ↑, pertinence = 1 (inchangé). Avec : pertinence visée = base + Σ (gain × valeur),
  bornée à [0, 1], rejointe en « inertie » secondes ; elle multiplie les propositions du
  comportement ; sous son seuil, il tourne mais n'exprime aucune commande (« peu motivé »).
  Gain négatif = diminue. Les câbles ↑ peuvent partir d'une perception, d'un état ou d'un
  comportement, et viser un comportement ou un état. Inhibition, suppression, reset et modulation
  sont inchangés et restent distincts.
- **Sélecteur** (un canal) : reçoit des commandes et en transmet une. Modes : poids maximal,
  tirage selon les poids ; réglages : seuil, inertie (bonus à la proposition déjà retenue), durée
  minimale d'une décision, part d'aléatoire (suit la graine : reset exact).
- **Combinateur** (un canal combinable) : moyenne pondérée, somme, vote doux, direct. Refusé pour
  « Manger », qui ne se fusionne pas.
- Chaque canal peut avoir son sélecteur ou son combinateur, ou aucun (règle du canal de la couche
  motrice, comme avant). Il n'y a pas d'arbitre central.
- Visualisation : états d'un comportement « Non retenu » (propose mais un sélecteur ne le retient
  pas) et « Peu motivé » ; barre bleue de pertinence ; propositions reçues par un sélecteur avec
  ✓ / ✗ ; inspecteur « Activation, exécution, expression ».
- Nœud « Pertinence du comportement » : le graphe interne peut lire sa propre pertinence.
