using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

[assembly: AssemblyVersion("0.3.2.0")]

namespace DefectLax
{
    [BepInPlugin("local.defect.plasmalax", "Defect Lax", "0.3.2")]
    public sealed class Plugin : BaseUnityPlugin
    {
        ConfigEntry<bool> body, skills, spurt, enabledMod;
        static Plugin current;
        readonly Dictionary<Slot, Texture2D> art = new Dictionary<Slot, Texture2D>();
        readonly List<Texture2D> textures = new List<Texture2D>();
        readonly Dictionary<Renderer, Skin> bindings = new Dictionary<Renderer, Skin>();
        readonly Dictionary<Slot, int> counts = new Dictionary<Slot, int>();
        readonly List<Renderer> stale = new List<Renderer>();
        readonly MaterialPropertyBlock scratch = new MaterialPropertyBlock();
        readonly Sprite[] frost = new Sprite[12], dark = new Sprite[12];
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        Scene arena;
        bool active, patched, frostReported, rockPatched, rockReported;
        float rockScanAt;
        Type rockBankType;
        float scanAt, reportAt;
        Harmony hook;
        string dir;

        void Awake()
        {
            current=this;
            dir=Path.Combine(Path.GetDirectoryName(Info.Location),"Art");
            enabledMod=Config.Bind("Skin","Enabled",true,"Enable the visual replacement on arena entry.");
            body=Config.Bind("Skin","Body",true,"Shell, face, inner cores, cables and boss title.");
            skills=Config.Bind("Skin","Orbs",true,"Lightning, glass, frost, plasma and dark boulders.");
            spurt=Config.Bind("Skin","SpurtAsLightning",true,"Use lightning for the two extra phase-two damage emitters.");
            SceneManager.sceneLoaded+=Loaded;
            SceneManager.sceneUnloaded+=Unloaded;
            Logger.LogInfo("Ready. Room filter = "+Targets.Arena);
            for (int i=0; i<SceneManager.sceneCount; ++i) Loaded(SceneManager.GetSceneAt(i), LoadSceneMode.Additive);
        }

        void Loaded(Scene s, LoadSceneMode mode)
        {
            if (!enabledMod.Value || !Targets.InArena(s.name) || (active && s==arena)) return;
            if (active) Clear();
            arena=s;
            try {
                LoadArt();
                active=true;
                if (body.Value) InstallTitleHook();
                if (skills.Value) { InstallHook(); InstallBoulderHook(); }
                int seen=0;
                foreach(GameObject root in s.GetRootGameObjects())
                    foreach(Renderer r in root.GetComponentsInChildren<Renderer>(true)) {
                        if (!(r is MeshRenderer || r is SpriteRenderer || r is ParticleSystemRenderer)) continue;
                        string n=r.name;
                        if (r is SpriteRenderer && n!="lifeblood_pustule_large") continue;
                        if (r is ParticleSystemRenderer && !(n=="explosions" || n=="Pt Charge Explosions" ||
                            n=="burst" || n=="burst (1)" || n.StartsWith("particle_barrel_splash",StringComparison.Ordinal) ||
                            n.StartsWith("blue_vine_burst_particle_projectiles",StringComparison.Ordinal))) continue;
                        Slot slot=Targets.Classify(PathOf(r.transform));
                        if (slot!=Slot.None) { Bind(r,slot); ++seen; }
                    }
                if (body.Value) LinkHeadToShell();
                if (skills.Value) { ScanPool(); ScanBoulders(); rockScanAt=Time.unscaledTime+.45f; }
                reportAt=Time.unscaledTime+4;
                scanAt=Time.unscaledTime+.25f;
                Logger.LogInfo("Entered "+s.name+" | candidates="+seen+" | "+Summary());
                if (body.Value && !counts.ContainsKey(Slot.Head)) Logger.LogWarning("Head not matched. Check game build and hierarchy.");
            } catch(Exception e) { Logger.LogError("Cannot attach. Restoring original visuals. "+e); Clear(); }
        }

        static string PathOf(Transform node)
        {
            var parts=new Stack<string>();
            while(node) { parts.Push(node.name); node=node.parent; }
            return "/"+String.Join("/",parts.ToArray());
        }
        string Summary()
        {
            List<string> entries=new List<string>();
            foreach(var kv in counts) entries.Add(kv.Key+"="+kv.Value);
            return String.Join(", ",entries.ToArray());
        }
        void Unloaded(Scene s) { if(active && s==arena) Clear(); }
        void OnDestroy()
        {
            SceneManager.sceneLoaded-=Loaded;
            SceneManager.sceneUnloaded-=Unloaded;
            Clear();
            if(current==this) current=null;
        }
        void OnDisable() { if(active) Clear(); }

        Texture2D Read(string file, int w, int h, bool keepReadable=false)
        {
            string path=Path.Combine(dir,file+".png");
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,false);
            textures.Add(tex);
            if (!ImageConversion.LoadImage(tex,File.ReadAllBytes(path),!keepReadable) || tex.width!=w || tex.height!=h)
                throw new InvalidDataException(file+" expected "+w+" x "+h);
            tex.name="DefectLax_"+file;
            tex.wrapMode=TextureWrapMode.Clamp;
            tex.filterMode=FilterMode.Bilinear;
            tex.hideFlags=HideFlags.HideAndDontSave;
            return tex;
        }
        void LoadArt()
        {
            if (!skills.Value && !body.Value) return;
            Texture2D atlas=Read("Whale",4096,4096);
            if(body.Value) {
                art[Slot.Head]=art[Slot.Ribbon]=art[Slot.Core]=atlas;
                art[Slot.Shell]=Read("Shell",2048,2048);
                art[Slot.Broken]=Read("Broken",2048,2048);
            }
            if(skills.Value) {
                art[Slot.Glass]=atlas;
                art[Slot.Lightning]=Read("Lightning",2304,192);
                if(spurt.Value) art[Slot.Spurt]=art[Slot.Lightning];
                art[Slot.Plasma]=Read("Plasma",768,192);
                art[Slot.ElectricRing]=Read("Discharge",768,192);
                art[Slot.PlasmaRing]=Read("IonBurst",768,192);
                LoadOrbFrames(Slot.Frost,frost);
                LoadOrbFrames(Slot.Dark,dark);
                frostReported=rockReported=false;
            }
        }

        // Never show the horizontal source strip on a renderer. Create twelve
        // full-UV cells once per arena, shared across all fruit instances.
        void LoadOrbFrames(Slot slot, Sprite[] frames)
        {
            const int size=192;
            var strip=Read(slot.ToString(),size*frames.Length,size,true);
            var pixels=strip.GetPixels32();
            var cell=new Color32[size*size];
            for(int i=0;i<frames.Length;i++) {
                for(int y=0;y<size;++y)
                    Array.Copy(pixels,y*strip.width+i*size,cell,y*size,size);
                var tex=new Texture2D(size,size,TextureFormat.RGBA32,false);
                textures.Add(tex);
                tex.name="DefectLax_"+slot+"_"+i;
                tex.wrapMode=TextureWrapMode.Clamp;
                tex.filterMode=FilterMode.Bilinear;
                tex.hideFlags=HideFlags.HideAndDontSave;
                tex.SetPixels32(cell);
                tex.Apply(false,true);
                frames[i]=Sprite.Create(tex,new Rect(0,0,size,size),new Vector2(.5f,.5f),size,0,SpriteMeshType.FullRect);
                frames[i].name=tex.name;
                frames[i].hideFlags=HideFlags.HideAndDontSave;
            }
            art[slot]=frames[0].texture;
            textures.Remove(strip);
            Object.Destroy(strip);
        }

        // Roar selects the standard or backer-credits prefix. The HUD appends
        // _MAIN, _SUB and _SUPER. Only replace the main line at lookup time.
        void InstallTitleHook()
        {
            try {
                Type type=Type.GetType("TeamCherry.Localization.Language, TeamCherry.Localization",false)
                    ?? AccessTools.TypeByName("TeamCherry.Localization.Language");
                if(type==null) return;
                var original=AccessTools.Method(type,"Get",new[]{typeof(string),typeof(string)});
                if(original==null || !original.IsStatic || original.ReturnType!=typeof(string)) return;
                if(hook==null) hook=new Harmony("local.defect.plasmalax.pool");
                hook.Patch(original,postfix:new HarmonyMethod(typeof(Plugin),"OnBossTitle"));
            } catch(Exception e) { Logger.LogWarning("Keeping the original boss title. "+e.Message); }
        }
        static void OnBossTitle(string __0,string __1,ref string __result)
        {
            if(__1!="Titles" || (__0!="BAY_BLUE_WHALE_MAIN" && __0!="BAY_BLUE_WHALE_BC_MAIN")) return;
            var p=current;
            if(!p || !p.active || !p.enabledMod.Value || !p.body.Value) return;
            __result="\u6545\u969c\u673a\u5668\u4eba";
            p.Logger.LogInfo("Replaced boss title "+__0);
        }

        // A pooled shot can live in a persistent scene. Patch only the rendering
        // component while in the arena. No projectile scripts or state machines are changed.
        void InstallHook()
        {
            try {
                Type type=Type.GetType("tk2dSpriteAnimator, TeamCherry.TK2D",false);
                if(type==null) return;
                MethodInfo original=AccessTools.Method(type,"OnEnable");
                if(original==null) return;
                if(hook==null) hook=new Harmony("local.defect.plasmalax.pool");
                hook.Patch(original,postfix:new HarmonyMethod(typeof(Plugin),"OnAnimatedObject"));
                patched=true;
            } catch(Exception e) { Logger.LogWarning("Using pooled-renderer scan. "+e.Message); }
        }
        // The boulder pool reparents its roots. Only observe its two sprite
        // choices, after the game's random choice has already been made.
        void InstallBoulderHook()
        {
            try {
                Type t=Type.GetType("ActivateRandomChild, Assembly-CSharp",false) ?? AccessTools.TypeByName("ActivateRandomChild");
                if(t==null || !typeof(Component).IsAssignableFrom(t)) return;
                rockBankType=t;
                var original=AccessTools.Method(t,"DoActivateRandomChildren",Type.EmptyTypes);
                if(original==null) return;
                if(hook==null) hook=new Harmony("local.defect.plasmalax.pool");
                hook.Patch(original,postfix:new HarmonyMethod(typeof(Plugin),"OnRockChoice"));
                rockPatched=true;
            } catch(Exception e) { Logger.LogWarning("Using boulder pool scan. "+e.Message); }
        }
        static bool IsRockBank(Transform bank)
        {
            if(!bank || bank.name!="Sprites") return false;
            var b=bank.parent;
            if(!b || b.name!="Boulder") return false;
            var p=b.parent;
            return p && p.name=="Positioner" && p.parent && Targets.Boulder(p.parent.name);
        }
        static void OnRockChoice(Component __instance)
        {
            if(!current || !current.active || !__instance || __instance.name!="Sprites") return;
            try {
                var bank=__instance.transform;
                if(!IsRockBank(bank))return;
                for(int i=0;i<bank.childCount;++i) {
                    var child=bank.GetChild(i);
                    if(child.name=="Sprite" || child.name=="Sprite (1)")
                        current.Bind(child.GetComponent<SpriteRenderer>(),Slot.Dark);
                }
            } catch(Exception ex) {current.Logger.LogWarning("Boulder binding: "+ex.Message);}
        }
        void ScanBoulders()
        {
            if(rockBankType!=null) {
                foreach(var bank in Object.FindObjectsByType(rockBankType,FindObjectsInactive.Include,FindObjectsSortMode.None))
                    OnRockChoice(bank as Component);
                return;
            }
            foreach(var r in Object.FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Include,FindObjectsSortMode.None)){
                if(!r || bindings.ContainsKey(r))continue;
                string n=r.name;
                if((n=="Sprite" || n=="Sprite (1)") && IsRockBank(r.transform.parent)) Bind(r,Slot.Dark);
            }
        }
        static void OnAnimatedObject(Component __instance)
        {
            if(!current || !current.active || !__instance || !Targets.Glass(__instance.name)) return;
            try { current.Bind(__instance.GetComponent<MeshRenderer>(),Slot.Glass); }
            catch(Exception ex) { current.Logger.LogWarning("Skipping pooled renderer. "+ex.Message); }
        }
        void ScanPool()
        {
            foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if(Targets.Glass(r.name)) Bind(r,Slot.Glass);
        }

        sealed class Skin
        {
            internal Renderer src;
            internal MaterialPropertyBlock before;
            internal Slot slot;
            internal Texture2D tex;
            internal SpriteRenderer orb,originalSprite;
            internal bool oldOff;
            internal int phase;
            internal CircleCollider2D hitCircle;
            internal Sprite previousFrame;
            internal Animator animator;
            internal AnimatorCullingMode priorCull;
            internal bool warning;
            internal float side;
            internal Vector3 offset;
            internal Renderer cover;
            internal int priorOrder, appliedOrder;
            internal bool orderChanged;
        }
        void LinkHeadToShell()
        {
            Skin head=null;
            Renderer shell=null;
            foreach(var v in bindings.Values) {
                if(v.slot==Slot.Head) head=v;
                if(v.slot==Slot.Shell) shell=v.src;
            }
            if(head==null || !shell) return;
            head.cover=shell;
            KeepBehindCollar(head);
        }
        static void KeepBehindCollar(Skin v)
        {
            Renderer face=v.src,cover=v.cover;
            if(!face || !cover || face.sortingLayerID!=cover.sortingLayerID) return;
            int order=face.sortingOrder;
            if(!v.orderChanged || order!=v.appliedOrder) v.priorOrder=order;
            int wanted=Math.Min(v.priorOrder,Math.Max(-32768,cover.sortingOrder-1));
            if(order!=wanted) face.sortingOrder=wanted;
            v.appliedOrder=wanted;
            v.orderChanged=wanted!=v.priorOrder;
        }
        void Bind(Renderer r, Slot slot)
        {
            Texture2D tex;
            if(!r || !art.TryGetValue(slot,out tex) || bindings.ContainsKey(r)) return;
            var particles = r as ParticleSystemRenderer;
            if(particles) {
                var sys=particles.GetComponent<ParticleSystem>();
                if(!sys) return;
                var uv=sys.textureSheetAnimation;
                if(!uv.enabled || uv.numTilesX!=tex.width/192 || uv.numTilesY!=1) {
                    Logger.LogWarning("Skipping changed particle sheet on "+r.name); return;
                }
            } else if(slot!=Slot.Frost && slot!=Slot.Dark && !(r is MeshRenderer)) return;
            Skin v=new Skin {src=r,slot=slot,tex=tex};
            if(slot==Slot.Frost || slot==Slot.Dark) {
                v.originalSprite=r as SpriteRenderer;
                if(!v.originalSprite) return;
                v.oldOff=r.forceRenderingOff;
                v.phase=bindings.Count%12;
                var child=new GameObject("DefectLax."+slot);
                child.hideFlags=HideFlags.DontSave;
                child.layer=r.gameObject.layer;
                child.transform.SetParent(r.transform,false);
                v.orb=child.AddComponent<SpriteRenderer>();
                // Use the built-in sprite path with no inherited atlas, UV or
                // colour-flash property block. The source sprite stays intact.
                v.hitCircle=slot==Slot.Dark ? r.GetComponent<CircleCollider2D>() : (r.transform.parent ? r.transform.parent.GetComponent<CircleCollider2D>() : null);
                v.animator=slot==Slot.Frost ? r.GetComponent<Animator>() : null;
                if(v.animator) {
                    v.priorCull=v.animator.cullingMode;
                    v.animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
                }
                v.side=3.0f;
                if(v.hitCircle && v.hitCircle.radius>0) {
                    // Interior orb spans about 124 pixels of each 192 px square.
                    v.side=2f*v.hitCircle.radius*(192f/(slot==Slot.Dark?122f:124f));
                }
                v.orb.enabled=false;
            } else {
                v.before=new MaterialPropertyBlock();
                r.GetPropertyBlock(v.before);
            }
            bindings.Add(r,v);
            if(!counts.ContainsKey(slot)) counts[slot]=0;
            counts[slot]++;
            Draw(v);
        }

        void Draw(Skin v)
        {
            Renderer r=v.src;
            if (!r || !r.gameObject.activeInHierarchy) return;
            if(v.slot!=Slot.Frost && v.slot!=Slot.Dark) {
                if(v.slot==Slot.Head) KeepBehindCollar(v);
                // Keep unrelated values (hit flash, tints, dissolve) intact.
                r.GetPropertyBlock(scratch);
                if (scratch.GetTexture(MainTex)!=v.tex) {
                    r.GetPropertyBlock(v.before);
                    scratch.SetTexture(MainTex,v.tex);
                    r.SetPropertyBlock(scratch);
                }
                return;
            }
            if(!v.orb) { r.forceRenderingOff=v.oldOff; if(v.animator) v.animator.cullingMode=v.priorCull; return; }
            var source=v.originalSprite;
            var orb=v.orb;
            Sprite old=source.sprite;
            bool visible=source.enabled && old!=null && !v.oldOff;
            if (visible) {
                if(v.previousFrame!=old) {
                    v.previousFrame=old;
                    v.warning=v.slot==Slot.Frost && old.name.IndexOf("sizzle",StringComparison.OrdinalIgnoreCase)>=0;
                    if(!v.hitCircle && !v.warning) {
                        v.offset=old.bounds.center;
                        v.side=Mathf.Max(old.bounds.size.x,old.bounds.size.y)*1.48f;
                    }
                }
                Vector3 center=v.offset;
                if(v.hitCircle && v.slot==Slot.Dark) {
                    center=v.hitCircle.offset;
                } else if(v.hitCircle) {
                    // Position relative to the current local transform, including
                    // mirrored stems. Neither collider nor animator is resized.
                    Vector2 c=v.hitCircle.offset;
                    var tr=source.transform;
                    var local=Quaternion.Inverse(tr.localRotation)*(new Vector3(c.x,c.y,0)-tr.localPosition);
                    var sc=tr.localScale;
                    if(Mathf.Abs(sc.x)>1e-4f && Mathf.Abs(sc.y)>1e-4f)
                        center=new Vector3(local.x/sc.x,local.y/sc.y,0);
                } else {
                    if(source.flipX) center.x=-center.x;
                    if(source.flipY) center.y=-center.y;
                }
                orb.transform.localPosition=center;
                float pulse=v.warning?.5f+.5f*Mathf.Cos(Time.time*37.69911f):0f;
                float size=v.side*(1f+.065f*pulse);
                orb.transform.localScale=new Vector3(size,size,1);
                Sprite[] frames=v.slot==Slot.Dark?dark:frost;
                int id=(Mathf.FloorToInt(Time.time*(v.slot==Slot.Dark?8f:12f))+v.phase)%frames.Length;
                if(orb.sprite!=frames[id]) orb.sprite=frames[id];
                Color tint=source.color;
                if(v.warning) {
                    float flash=1f+.5f*pulse;
                    tint.r*=flash; tint.g*=flash; tint.b*=flash;
                }
                orb.color=tint;
                orb.flipX=source.flipX; orb.flipY=source.flipY;
                orb.sortingLayerID=source.sortingLayerID;
                orb.sortingOrder=source.sortingOrder;
                orb.maskInteraction=source.maskInteraction;
                if(v.slot==Slot.Dark && !rockReported) {
                    Logger.LogInfo("Dark boulder visible | "+source.name+" frame="+id+" size="+size);
                    rockReported=true;
                }
                if(v.slot==Slot.Frost && !frostReported && v.hitCircle) {
                    var mat=orb.sharedMaterial;
                    Logger.LogInfo("Frost visible | frame="+id+" texture="+orb.sprite.texture.width+"x"+orb.sprite.texture.height+
                        " shader="+(mat && mat.shader?mat.shader.name:"none")+" radius="+v.hitCircle.radius+" source="+old.name);
                    frostReported=true;
                }
            }
            orb.enabled=visible;
            r.forceRenderingOff=visible || v.oldOff;
        }

        void LateUpdate()
        {
            if(!active) return;
            if (!arena.IsValid() || !arena.isLoaded) { Clear(); return; }
            if(!enabledMod.Value) { Clear(); return; }
            if(skills.Value && Time.unscaledTime>=scanAt) {
                if(!patched) ScanPool();
                scanAt=Time.unscaledTime+.15f;
            }
            if(skills.Value && !rockPatched && Time.unscaledTime>=rockScanAt) {
                ScanBoulders(); rockScanAt=Time.unscaledTime+.45f;
            }
            if(reportAt>0 && Time.unscaledTime>=reportAt) {
                Logger.LogInfo("Renderer bindings | "+Summary()); reportAt=-1;
            }
            foreach (var pair in bindings) {
                if(!pair.Key) { stale.Add(pair.Key); continue; }
                try { Draw(pair.Value); }
                catch(Exception e) {
                    Logger.LogWarning("Restoring "+pair.Value.slot+" "+e.Message);
                    Restore(pair.Value); stale.Add(pair.Key);
                }
            }
            foreach(var r in stale) bindings.Remove(r);
            stale.Clear();
        }
        void Restore(Skin v)
        {
            if(v.src) {
                if(v.orderChanged && v.src.sortingOrder==v.appliedOrder) v.src.sortingOrder=v.priorOrder;
                if(v.slot==Slot.Frost || v.slot==Slot.Dark) { v.src.forceRenderingOff=v.oldOff; if(v.animator) v.animator.cullingMode=v.priorCull; }
                else {
                    v.src.GetPropertyBlock(scratch);
                    if(scratch.GetTexture(MainTex)==v.tex) {
                        var prev=v.before.GetTexture(MainTex);
                        if(prev) {
                            scratch.SetTexture(MainTex,prev);
                            v.src.SetPropertyBlock(scratch);
                        } else {
                            // Unity has no RemoveProperty. Keep the latest flash values when
                            // restoring the original absence of a per-renderer texture.
                            int flash=Shader.PropertyToID("_FlashAmount");
                            int tint=Shader.PropertyToID("_FlashColor");
                            if(scratch.HasFloat(flash)) v.before.SetFloat(flash,scratch.GetFloat(flash));
                            if(scratch.HasColor(tint)) v.before.SetColor(tint,scratch.GetColor(tint));
                            v.src.SetPropertyBlock(v.before.isEmpty?null:v.before);
                        }
                    }
                }
            }
            if(v.orb) { v.orb.enabled=false; Object.Destroy(v.orb.gameObject); }
        }
        void Clear()
        {
            active=false;
            if(hook!=null) {
                try { hook.UnpatchSelf(); } catch(Exception e) { Logger.LogWarning(e.Message); }
                hook=null;
            }
            patched=rockPatched=false;
            rockBankType=null;
            foreach(var v in bindings.Values) Restore(v);
            if(bindings.Count>0) Logger.LogInfo("Detached | "+Summary());
            bindings.Clear(); counts.Clear(); stale.Clear(); scratch.Clear();
            for(int i=0;i<frost.Length;i++) { if(frost[i]) Object.Destroy(frost[i]); frost[i]=null; if(dark[i]) Object.Destroy(dark[i]); dark[i]=null; }
            foreach(var tex in textures) if(tex) Object.Destroy(tex);
            textures.Clear(); art.Clear();
        }
    }
}
