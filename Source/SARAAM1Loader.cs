using UnityEngine;
using System;
using System.IO;
using HarmonyLib;
using System.Reflection;
using BepInEx;
using System.Linq;
using Mirage;
using System.Collections.Generic;


namespace SARAAM1_Mod
{
    [BepInPlugin("com.bruhboi.SARAAM1", "SARAAM1", "1.1.2")]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)] //Soft dependancy
    public class Plugin: BaseUnityPlugin
    {
        void Awake()
        {
            //Run the patch
            var harmony = new Harmony("com.bruhboi.SARAAM1");
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            Logger.LogMessage("SARAAM1 succesfully loaded!");


            //Runs if Blueprinter is present. This ensures that the Glaive is present on modded aircraft
            if(BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.nikkorap.blueprinter"))
            {
                Logger.LogMessage("Blueprinter detected. Adjusting patch");
                BPConitionalPatch(harmony);
            }

        }

        void BPConitionalPatch(Harmony harmony)
        {
            //Target Blueprinter's PatchRunner
            Type targetType = AccessTools.TypeByName("Blueprinter.PatchRunner");
            MethodInfo targetMethod = AccessTools.Method(targetType, "ApplyAllOps");
            MethodInfo prefixMethod = AccessTools.Method(typeof(SARAAM1BPPatch), nameof(SARAAM1BPPatch.PostFix));

            // Apply patch
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
            Logger.LogInfo("Conditional patch successfully injected!");

        }

    }


    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
    public class SARAAM1Loader
    {

        public static Dictionary<WeaponMount, WeaponMount> mountMap = new Dictionary<WeaponMount, WeaponMount>();
        public static Encyclopedia encyclopediaInstance;
        public static WeaponInfo SARAAM1Info;
        static Encyclopedia successfullyInitializedEncyclopedia;
        static AssetBundle cachedResourceBundle;

        [HarmonyPrefix]
        //[HarmonyPriority(Priority.VeryLow)]
        public static void PreFix(Encyclopedia __instance)
        {
            if (ReferenceEquals(__instance, successfullyInitializedEncyclopedia))
            {
                ApplyWeaponMounts();
                return;
            }
            SARAAM1Logger.PrintMessage("Starting Patch...");
            encyclopediaInstance = __instance;
            AddWeapon();
            SARAAM1Logger.PrintMessage("Patch Complete!");
        }


        static void AddWeapon()
        {
            //Core that sets up everything one by one

            //Get the Scythe's info
            MissileDefinition oldDefinition = encyclopediaInstance.missiles.Find(obj => obj.unitName == "AAM-29 Scythe");

            //Create the new objects
            GameObject newPrefab = UnityEngine.Object.Instantiate(oldDefinition.unitPrefab);
            MissileDefinition newDefinition = UnityEngine.Object.Instantiate(oldDefinition);
            Missile newMissile = newPrefab.GetComponent<Missile>();
            WeaponInfo newInfo = UnityEngine.Object.Instantiate(newMissile.GetWeaponInfo());

            //Prefab
            UnityEngine.Object.DontDestroyOnLoad(newPrefab);
            newPrefab.SetActive(false);
            newPrefab.name = SARAAM1Details.nameKey;
            
            //MissileDefinition
            newDefinition.name = SARAAM1Details.nameKey;
            newDefinition.unitName = SARAAM1Details.name;
            newDefinition.description = SARAAM1Details.description;
            newDefinition.mass = SARAAM1Details.mass;
            newDefinition.length = SARAAM1Details.length;
            newDefinition.unitPrefab = newPrefab;
            newDefinition.jsonKey = SARAAM1Details.nameKey;
            newDefinition.value = SARAAM1Details.cost;
            encyclopediaInstance.missiles.Add(newDefinition);

            //WeaponInfo
            newInfo.weaponPrefab = newPrefab;
            newInfo.name = SARAAM1Details.nameKey + "_info";
            newInfo.weaponName = SARAAM1Details.name;
            newInfo.shortName = SARAAM1Details.name;
            newInfo.description = SARAAM1Details.description;
            newInfo.targetRequirements.maxRange = SARAAM1Details.maxRange;
            newInfo.targetRequirements.minRange = SARAAM1Details.minRange;
            newInfo.costPerRound = SARAAM1Details.cost;
            newInfo.massPerRound = SARAAM1Details.mass;
            newInfo.dragCoef = SARAAM1Details.dragCoeff;
            SARAAM1Info = newInfo;

            //Missile properties
            newMissile.definition = newDefinition;
            Traverse t = Traverse.Create(newMissile);
            t.Field("info").SetValue(newInfo);
            t.Field("mass").SetValue(SARAAM1Details.mass);
            t.Field("finArea").SetValue(SARAAM1Details.finArea);
            t.Field("blastYield").SetValue(SARAAM1Details.warheadMass);
            t.Field("torque").SetValue(SARAAM1Details.torque);
            t.Field("gLimit").SetValue(SARAAM1Details.gLimit);

            //Setup the missile motors
            SetupMissileMotors(newMissile);
            SARAAM1Logger.PrintMessage("Missile object and values set up!");

            //Set up the other stuff
            try
            { NetworkIdentity newIdentity = SetupNetworkIdentity(newPrefab); }
            catch (Exception ex) 
            { SARAAM1Logger.PrintError("Failed to setup Networking! Error: " + ex.Message); return; }

            SARAAM1Logger.PrintMessage("Network Identity succesfully set up!");


            //Setup the SARH Seeker
            SetupMissileSeeker(newPrefab, newMissile);
            SARAAM1Logger.PrintMessage("SARH missile seeker set up!");


            //Sets the models and materials
            SetupMissileVisual(newPrefab, newInfo);
            SARAAM1Logger.PrintMessage("Missile visuals set up!");


            //Setup the mounts
            try
            { SetupWeaponMounts(oldDefinition, newPrefab, newInfo); }
            catch (Exception ex) { SARAAM1Logger.PrintError("Failed to setup weapon mounts! Error: " + ex.Message); return; }

            SARAAM1Logger.PrintMessage("Missile mounts set up!");
            successfullyInitializedEncyclopedia = encyclopediaInstance;

        }

        static NetworkIdentity SetupNetworkIdentity(GameObject prefab)
        {
            //This creates a new network identity for the new missile, otherwise network fails to instantiate it
            NetworkIdentity newId = prefab.gameObject.GetComponent<NetworkIdentity>();
            newId.PrefabHash = prefab.GetHashCode();
            newId.ClearNetworkBehaviourCache();
            Traverse traverse = Traverse.Create(newId);
            traverse.Field("_hasSpawned").SetValue(false);
            traverse.Method("NetworkReset", Array.Empty<object>());

            return newId;
        }

        static void SetupMissileMotors(Missile missile)
        {
            Traverse motorsField = Traverse.Create(missile).Field("motors");
            Array originalArray = motorsField.GetValue<Array>();

            //This gets the Missile.Motor object, which is private
            Type motorElementType = originalArray.GetType().GetElementType();

            //Create a new motor array
            Array newArray = Array.CreateInstance(motorElementType, 1);
            object firstMotor = originalArray.GetValue(0);

            //Edit the motor properties
            Traverse t = Traverse.Create(firstMotor);
            t.Field("thrust").SetValue(SARAAM1Details.thrust);
            t.Field("burnTime").SetValue(SARAAM1Details.burnTime);
            t.Field("fuelMass").SetValue(SARAAM1Details.fuelMass);

            //Set the new motor
            newArray.SetValue(firstMotor, 0);
            motorsField.SetValue(newArray);

        }

        static void SetupMissileSeeker(GameObject prefab, Missile missile)
        {
            //Destroys the old ARH seeker and adds the new SARH seeker
            UnityEngine.Object.Destroy(prefab.GetComponent<ARHSeeker>());

            AASARHSeeker newSeeker = prefab.AddComponent<AASARHSeeker>();
            Traverse.Create(missile).Field("seeker").SetValue(newSeeker);

        }

        static void SetupMissileVisual(GameObject prefab, WeaponInfo info)
        {
            //Loads the AssetBundle and replaces the model, materials, and icons
            AssetBundle bundle = GetResourceBundle();
            GameObject resourceObject = bundle.LoadAsset<GameObject>(bundle.GetAllAssetNames()[0]);
            Sprite weaponSprite = bundle.LoadAsset<Sprite>("weaponIcon_SARAAM1");

            prefab.GetComponent<MeshFilter>().sharedMesh = resourceObject.GetComponent<MeshFilter>().mesh;
            prefab.GetComponent<MeshRenderer>().sharedMaterial = resourceObject.GetComponent<MeshRenderer>().material;

            Material mat = prefab.GetComponent<MeshRenderer>().sharedMaterial;
            Shader gameShader = Shader.Find(mat.shader.name);
            mat.shader = gameShader;

            info.weaponIcon = weaponSprite;
        }

        public static void SetupWeaponMounts(MissileDefinition oldDefinition, GameObject prefab, WeaponInfo info)
        {
            //Get all the Scythe's mount;
            WeaponInfo oldMissileInfo = oldDefinition.unitPrefab.GetComponent<Missile>().GetWeaponInfo();
            WeaponMount[] mounts = Resources.FindObjectsOfTypeAll<WeaponMount>().Where(m => m.info == oldMissileInfo).ToArray();

            //Mount map stores old and new mounts
            //Dictionary<WeaponMount, WeaponMount> mountMap = new Dictionary<WeaponMount, WeaponMount>();

            //Create a hidden root to store the runtime prefabs
            GameObject hiddenRoot = new GameObject("SARAAM1_MOUNTS");
            hiddenRoot.SetActive(false);
            GameObject.DontDestroyOnLoad(hiddenRoot);


            foreach (WeaponMount mount in mounts)
            {
                //Duplicate each mount and set it up
                WeaponMount newMount = UnityEngine.Object.Instantiate(mount);
                GameObject newMountPrefab = UnityEngine.Object.Instantiate(newMount.prefab);
                newMountPrefab.name = newMountPrefab.name.Replace("AAM2", SARAAM1Details.nameKey);
                newMountPrefab.name = newMountPrefab.name.Replace("(Clone)", "");
                newMountPrefab.transform.SetParent(hiddenRoot.transform);
                newMount.name = newMount.name.Replace("AAM2", SARAAM1Details.nameKey);
                newMount.mountName = newMount.mountName.Replace("AAM-29 Scythe", SARAAM1Details.name);
                newMount.info = info;
                newMount.jsonKey = newMount.jsonKey.Replace("AAM2", SARAAM1Details.nameKey);


                newMount.prefab = newMountPrefab;
                newMount.dontAutomaticallyAddToEncyclopedia = false;

                MountedMissile[] mountedMissiles = newMountPrefab.GetComponentsInChildren<MountedMissile>(true);

                //Fix the missile models
                foreach (MountedMissile missile in mountedMissiles)
                {
                    missile.info = info;
                    missile.GetComponent<MeshFilter>().sharedMesh = prefab.GetComponent<MeshFilter>().sharedMesh;
                    missile.GetComponent<MeshRenderer>().sharedMaterial = prefab.GetComponent<MeshRenderer>().sharedMaterial;
                }


                mountMap.Add(mount, newMount);
                encyclopediaInstance.weaponMounts.Add(newMount);

                //Encyclopedia.WeaponLookup[newMount.jsonKey] = newMount;
            }

            ApplyWeaponMounts();

        }

        public static void ApplyWeaponMounts()
        {
            //Loop through each aircraft in the game
            foreach (WeaponManager manager in Resources.FindObjectsOfTypeAll<WeaponManager>())
            {
                //This rules out the Compass. Can't find a better way than this
                if (manager.hardpointSets[0].name == "Weapon Bay")
                    continue;


                foreach (HardpointSet set in manager.hardpointSets)
                {
                    if (set == null)
                        continue;

                    foreach (var pair in mountMap)
                    {
                        //If the set has a Scythe, add the Glaive
                        if (set.weaponOptions.Contains(pair.Key) && !set.weaponOptions.Contains(pair.Value))
                        {
                            set.weaponOptions.Add(pair.Value);
                        }
                    }
                }
            }
        }
        
        static AssetBundle GetResourceBundle()
        {
            if (cachedResourceBundle != null) return cachedResourceBundle;
            //Just gets the embedded AssetBundle
            AssetBundle bundle;
            var assembly = Assembly.GetExecutingAssembly();
            string resourcePath = "SARAAM1.Resources.saraam1.bundle";

            using (Stream stream = assembly.GetManifestResourceStream(resourcePath))
            {
                if (stream == null)
                {
                    Debug.LogError("Could not find Bundle!");
                    return null;
                }

                bundle = cachedResourceBundle = AssetBundle.LoadFromStream(stream);
            }

            return bundle;

        }


    }

    public static class SARAAM1BPPatch
    {
        public static void PostFix()
        {
            SARAAM1Logger.PrintMessage("Blueprinter patches complete, Resetting weapon mounts...");
            SARAAM1Loader.ApplyWeaponMounts();
            SARAAM1Logger.PrintMessage("Reset Complete");
   
        }
    }

    //All the details for the SARAAM1 are kept here
    public class SARAAM1Details
    {
        //Details
        public static string name = "AAM-21 Glaive";
        public static string shortName = "AAM-21";
        public static string nameKey = "SARAAM1";
        public static string description = "The AAM-21 Glaive is an older air-to-air missile that features a heavy warhead, a powerful motor " +
                                           "for high speed, large fins for stability, and a Semi-Active radar seeker that alows the missile " +
                                           "to change target mid-flight. Launching aircraft must keep the target selected and within their " +
                                           "radar's cone, otherwise the missile will lose its lock and miss";
        public static float cost = 0.55f;


        //Physics
        public static float mass = 145;
        public static float length = 3.4f;
        public static float warheadMass = 21;

        public static float range = 31;
        public static float deltaV = 4650;
        public static float torque = 5;
        public static float gLimit = 50;
        
        public static float finArea = 0.65f;
        public static float dragCoeff = 0.1f;

        //Motor
        public static float burnTime = 4.5f;
        public static float thrust = 35000f;
        public static float fuelMass = 50f;

        //Seeker
        public static float minRange = 1500;
        public static float maxRange = 31000;
    }

    //Log messages
    public class SARAAM1Logger
    {
        public static void PrintMessage(string message)
        {
            Debug.Log("[SARAAM1]: " + message);
        }

        public static void PrintError(string message)
        {
            Debug.Log("[SARAAM1 ERROR]: " + message);
        }
    }

    
    
}
