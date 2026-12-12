namespace RoadIncidents
{
    public static class Debrief
    {
        public static string Choose(Language lang,string en,string fr,string nl)
        {return lang==Language.French?fr:(lang==Language.Dutch?nl:en);}
        public static string WeatherName(Weather w,Language l)
        {
            switch(w){
                case Weather.Cloudy:return Choose(l,"Cloudy","Nuageux","Bewolkt");
                case Weather.Fog:return Choose(l,"Fog","Brouillard","Mist");
                case Weather.Rain:return Choose(l,"Rain","Pluie","Regen");
                case Weather.Snow:return Choose(l,"Snow","Neige","Sneeuw");
                default:return Choose(l,"Sunny","Ensoleillé","Zonnig");
            }
        }
        public static string Title(Result r,Language l)
        {
            switch(r){
                case Result.DistractedCrash: return Choose(l,"Driver missed the stop","Le conducteur a manqué le signal","Bestuurder miste het stopsignaal");
                case Result.EarlyReleaseCrash:return Choose(l,"Lane opened too soon","Voie ouverte trop tôt","Rijstrook te vroeg vrijgegeven");
                case Result.EmergencyBlocked:return Choose(l,"Ambulance blocked for 5 seconds","Ambulance bloquée pendant 5 secondes","Ambulance 5 seconden geblokkeerd");
                case Result.Collision:return Choose(l,"Vehicle collision","Collision","Botsing");
                case Result.Clear:return Choose(l,"Junction cleared","Carrefour dégagé","Kruispunt vrij");
                default:return "";
            }
        }
        public static string Advice(Result r,Language l)
        {
            switch(r){
                case Result.DistractedCrash:return Choose(l,
                    "The approaching driver missed the earlier stop and hit crossing traffic. Whistle or repeat the stop while there is still room to brake.",
                    "Le conducteur a manqué le premier signal et a percuté un véhicule. Sifflez ou répétez le geste d’arrêt tant qu’il peut encore freiner.",
                    "De bestuurder miste het eerste stopsignaal en botste tegen het kruisende verkeer. Fluit of herhaal het stopsignaal zolang er nog ruimte is om te remmen.");
                case Result.EarlyReleaseCrash:return Choose(l,
                    "You released a vehicle while another was still crossing. Wait until the rear of the first vehicle clears the conflict area.",
                    "Vous avez donné le départ alors qu’un véhicule traversait encore. Attendez que son arrière ait dégagé la zone de conflit.",
                    "U liet een voertuig door terwijl een ander nog overstak. Wacht tot de achterkant van het eerste voertuig de conflictzone voorbij is.");
                case Result.EmergencyBlocked:return Choose(l,
                    "The ambulance was stationary for five consecutive seconds. Stop conflicting traffic, let vehicles inside clear, then wave the ambulance through.",
                    "L’ambulance est restée à l’arrêt cinq secondes de suite. Arrêtez les autres voies, laissez sortir les véhicules engagés puis faites passer l’ambulance.",
                    "De ambulance stond vijf seconden achter elkaar stil. Stop het kruisende verkeer, laat het kruispunt vrijmaken en geef de ambulance doorgang.");
                case Result.Collision:return Choose(l,"Two vehicles collided. Check both paths before opening a lane.","Deux véhicules sont entrés en collision. Vérifiez les deux trajectoires avant de libérer une voie.","Twee voertuigen zijn gebotst. Controleer beide routes voordat u een rijstrook vrijgeeft.");
                case Result.Clear:return Choose(l,"Everyone passed safely. Try another exercise.","Passage sans incident. Essayez un autre exercice.","Iedereen kon veilig doorrijden. Probeer een andere oefening.");
                default:return "";
            }
        }
    }
}
