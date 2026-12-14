using System.Collections.Generic;
using UnityEngine;

// La història del joc: el que explica la marieta guia en començar la partida, el que diu quan s'han lliurat totes les missions
// i com es diu cada marieta. És a Assets/Resources/Historia (Tools > TFG > Crear la història) i es pot canviar des de l'Inspector:
// cada element d'una llista de frases és una pantalla del quadre de diàleg
[CreateAssetMenu(fileName = "Historia", menuName = "TFG/Història")]
public class StoryData : ScriptableObject
{
    [System.Serializable]
    public class Character
    {
        public MissionData mission; // La missió que dona aquesta marieta
        public string name;         // El nom que surt al quadre de diàleg
    }

    [Header("Inici de la partida")]
    [Tooltip("Desmarca-ho per saltar-te la presentació mentre proves el joc")]
    public bool playIntro = true;
    [Tooltip("La marieta que dona aquesta missió és la guia: rep l'aranya en començar i li dona les gràcies al final. Si no n'hi ha cap, la més propera a l'aranya")]
    public MissionData guideMission;
    [TextArea(2, 4)]
    public List<string> introLines = new List<string>
    {
        "Ei, tu! Sí, sí, tu, l'aranya! Vine, no tinguis por!",
        "Has arribat amb el vent de la tempesta, oi? Jo soc l'Àvia Marieta. Benvinguda a la nostra illa!",
        "La tempesta d'ahir ens ho va capgirar tot: portes encallades, coses escampades... i algú s'ha quedat atrapat!",
        "Les marietes volem, però no tenim prou força per moure portes ni roques. Tu, en canvi, tens fil de teranyina!",
        "Alguns veïns encara tenen una mica de por de les aranyes... Si els ajudes, segur que canviaran d'idea.",
        "Les marietes que necessiten ajuda tenen un «!» a sobre del cap. Comença per mi: acosta't, que t'ensenyo la porta!",
    };
    [Tooltip("Avís que surt quan s'acaba la presentació")]
    public string introHint = "Parla amb les marietes que tenen un «!» a sobre del cap";

    [Header("Final (abans de la pantalla de victòria)")]
    [TextArea(2, 4)]
    public List<string> endingLines = new List<string>
    {
        "Ho has aconseguit! Has ajudat totes les marietes de l'illa!",
        "Les portes tornen a obrir-se, ho hem recuperat tot i ja no hi ha ningú atrapat.",
        "I mira: ja ningú no et té por. Ara aquesta illa també és casa teva!",
    };

    [Header("Personatges")]
    [Tooltip("El nom de les marietes que no són a la llista")]
    public string defaultName = "Marieta";
    public List<Character> characters = new List<Character>();

    // El nom de la marieta que dona una missió
    public string NameFor(MissionData mission)
    {
        if (mission != null)
        {
            foreach (Character character in characters)
            {
                if (character != null && character.mission == mission && !string.IsNullOrEmpty(character.name)) return character.name;
            }
        }
        return defaultName;
    }
}
