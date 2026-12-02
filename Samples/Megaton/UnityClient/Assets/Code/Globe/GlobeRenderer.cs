using Game.ClientCore;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// Draws a <see cref="SceneState"/> on the globe. It shows, hides and marks the cities of each scene it is given.
    /// Every frame it reads the current tick of the scenes' source (<see cref="ReadCurrentTick"/>) and has a
    /// <see cref="MissileTracker"/> reconcile the missiles with the scene and advance their flights: it launches a
    /// missile trail for each missile the tracker launches, moves the trails of the ones in flight, and detonates or
    /// fades out the ones the tracker retires. A scene is needed only when something changes.
    ///
    /// The static globe (ocean, land, lines, atmosphere) is part of the Globe prefab; this builds the cities from the
    /// <see cref="GlobeAsset"/> and draws the missiles and effects from pools of prefab instances.
    /// </summary>
    public sealed class GlobeRenderer : MonoBehaviour
    {
        /// <summary>How far above the globe's surface, relative to its radius, the city markers sit.</summary>
        const float CityLift = 1.012f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField] GlobeAsset   _globe;
        [SerializeField] CityMarker   _cityPrefab;
        [SerializeField] MissileTrail _missilePrefab;
        [SerializeField] GlobeEffect  _detonationPrefab;
        [SerializeField] GlobeEffect  _launchFlashPrefab;
        [SerializeField] GlobeEffect  _targetPingPrefab;
        [SerializeField] Transform    _cityRoot;
        [SerializeField] Transform    _effectRoot;
        [SerializeField] Camera       _camera;

        readonly MissileTracker _tracker = new MissileTracker();
        /// <summary>The trails of the missiles in flight, by missile id.</summary>
        readonly Dictionary<int, MissileTrail> _flying = new Dictionary<int, MissileTrail>();
        /// <summary>The trails of the missiles that have detonated or been withdrawn, fading out.</summary>
        readonly List<MissileTrail> _fading = new List<MissileTrail>();
        CityMarker[] _cities;
        /// <summary>The cities' materials in each bloc's colour, by the prefab's material and the colour.</summary>
        readonly Dictionary<(Material, Color), Material> _blocMaterials = new Dictionary<(Material, Color), Material>();
        bool[]       _listedCities;
        SceneState   _scene;
        ObjectPool<MissileTrail> _missilePool;
        Dictionary<GlobeEffect, ObjectPool<GlobeEffect>> _effectPools;

        /// <summary>The cities, indexed by world city id.</summary>
        public IReadOnlyList<CityMarker> Cities => _cities;

        /// <summary>
        /// Reads the current tick of the scenes' source, on the clock of the missiles' ticks. The renderer calls it every
        /// frame to place the missiles.
        /// </summary>
        public System.Func<double> ReadCurrentTick { get; set; } = () => 0;

        /// <summary>How many missiles are drawn, in flight or fading.</summary>
        public int MissileCount => _flying.Count + _fading.Count;

        void Awake()
        {
            _cities       = new CityMarker[_globe.Cities.Length];
            _listedCities = new bool[_cities.Length];
            foreach (GlobeAsset.City city in _globe.Cities)
            {
                CityMarker marker = Instantiate(_cityPrefab, _cityRoot);
                marker.Initialize(city.Id, city.Name, city.Position * CityLift, _globe.GetCityColor(city.Id), GetBlocMaterial);
                _cities[city.Id] = marker;
            }

            _missilePool = new ObjectPool<MissileTrail>(
                createFunc:      () => Instantiate(_missilePrefab, _effectRoot),
                actionOnGet:     missile => missile.gameObject.SetActive(true),
                actionOnRelease: missile => missile.gameObject.SetActive(false));

            _effectPools = new Dictionary<GlobeEffect, ObjectPool<GlobeEffect>>();
            foreach (GlobeEffect prefab in new[] { _detonationPrefab, _launchFlashPrefab, _targetPingPrefab })
                _effectPools[prefab] = CreateEffectPool(prefab);
        }

        void OnDestroy()
        {
            foreach (Material material in _blocMaterials.Values)
                Destroy(material);
        }

        /// <summary>
        /// A copy of <paramref name="source"/> in <paramref name="color"/>, at the source's alpha, made once and shared by
        /// the cities of that colour.
        /// </summary>
        Material GetBlocMaterial(Material source, Color color)
        {
            if (!_blocMaterials.TryGetValue((source, color), out Material material))
            {
                material = new Material(source) { name = $"{source.name} {ColorUtility.ToHtmlStringRGB(color)}" };
                Color tint = color;
                tint.a = source.GetColor(BaseColorId).a;
                material.SetColor(BaseColorId, tint);
                _blocMaterials.Add((source, color), material);
            }
            return material;
        }

        ObjectPool<GlobeEffect> CreateEffectPool(GlobeEffect prefab)
        {
            ObjectPool<GlobeEffect> pool = null;
            pool = new ObjectPool<GlobeEffect>(
                createFunc: () =>
                {
                    GlobeEffect effect = Instantiate(prefab, _effectRoot);
                    effect.Finished += finished => pool.Release(finished);
                    return effect;
                },
                actionOnGet:     effect => effect.gameObject.SetActive(true),
                actionOnRelease: effect => effect.gameObject.SetActive(false));
            return pool;
        }

        void Update()
        {
            _tracker.Update(_scene, ReadCurrentTick());
            ShowMissileChanges();

            float pulse = Mathf.Sin(Time.time * 12f);
            Quaternion cameraRotation = _camera.transform.rotation;
            IReadOnlyList<MissileFlight> inFlight = _tracker.InFlight;
            for (int ndx = 0; ndx < inFlight.Count; ndx++)
            {
                MissileTrail missile = _flying[inFlight[ndx].Missile.Id];
                missile.ShowProgress(inFlight[ndx].Progress, pulse);
                missile.FaceCamera(cameraRotation);
            }

            int kept = 0;
            for (int ndx = 0; ndx < _fading.Count; ndx++)
            {
                MissileTrail missile = _fading[ndx];
                if (missile.AdvanceFade(Time.deltaTime))
                    _fading[kept++] = missile;
                else
                    _missilePool.Release(missile);
            }
            _fading.RemoveRange(kept, _fading.Count - kept);

            float phase = Time.time * 5f;
            foreach (CityMarker city in _cities)
                city.ShowReticlePulse(phase);
        }

        /// <summary>
        /// Draw what the tracker's last update changed: a trail for each launched missile, then a detonation for each
        /// one that reached its target, which may be one launched in the same update, and a fade for each withdrawn one.
        /// </summary>
        void ShowMissileChanges()
        {
            IReadOnlyList<MissileView> launched = _tracker.Launched;
            for (int ndx = 0; ndx < launched.Count; ndx++)
            {
                MissileView  view    = launched[ndx];
                MissileTrail missile = _missilePool.Get();
                missile.Launch(view, _globe.Cities[view.FromCityId].Position, _globe.Cities[view.ToCityId].Position, _cities[view.FromCityId].Color);
                _flying.Add(view.Id, missile);
            }

            IReadOnlyList<MissileView> detonated = _tracker.Detonated;
            for (int ndx = 0; ndx < detonated.Count; ndx++)
            {
                MissileTrail missile = RetireTrail(detonated[ndx].Id);
                missile.StartFade(landed: true, duration: 0.8f);
                PlayEffect(_detonationPrefab, missile.Target, missile.Scale, missile.Color, seed: (uint)detonated[ndx].Id);
            }

            IReadOnlyList<MissileView> withdrawn = _tracker.Withdrawn;
            for (int ndx = 0; ndx < withdrawn.Count; ndx++)
                RetireTrail(withdrawn[ndx].Id).StartFade(landed: false, duration: 0.5f);
        }

        /// <summary>Move a missile's trail from the ones in flight to the fading ones, and return it.</summary>
        MissileTrail RetireTrail(int missileId)
        {
            MissileTrail missile = _flying[missileId];
            _flying.Remove(missileId);
            _fading.Add(missile);
            return missile;
        }

        /// <summary>
        /// Show <paramref name="scene"/>: reconcile the cities with it now, and the missiles from the next frame on.
        /// </summary>
        public void SetScene(SceneState scene)
        {
            _scene = scene;

            // Cities: a match lists its own cities with their population; the menu lists every city, with no population,
            // so they show their names. A city the scene does not list is hidden.
            System.Array.Clear(_listedCities, 0, _listedCities.Length);
            for (int ndx = 0; ndx < scene.Cities.Count; ndx++)
            {
                CityView view = scene.Cities[ndx];
                _listedCities[view.Id] = true;
                CityMarker city  = _cities[view.Id];
                bool       home  = scene.SelfBlocId >= 0 && _globe.Cities[view.Id].BlocId == scene.SelfBlocId;
                string     label = view.Population >= 0 ? view.Population.ToString() : city.Name;
                city.SetState(shown: true, view.Alive, home, view.Targetable, label);
            }
            foreach (CityMarker city in _cities)
            {
                if (!_listedCities[city.Id])
                    city.SetState(shown: false, alive: true, home: false, targetable: false, city.Name);
            }
        }

        /// <summary>
        /// The player's own launch, shown before the server confirms it: a flash at the launch site and a ping on the
        /// target.
        /// </summary>
        public void ShowLaunch(int fromCityId, int toCityId)
        {
            uint seed = (uint)(fromCityId * 1000 + toCityId);
            PlayEffect(_launchFlashPrefab, _globe.Cities[fromCityId].Position, 1f, _cities[fromCityId].Color, seed);
            PlayEffect(_targetPingPrefab, _globe.Cities[toCityId].Position, 1f, _cities[toCityId].Color, seed);
        }

        /// <summary>
        /// Clear what the last scene showed, so the next one starts from what a new renderer shows: no missiles or
        /// effects, every city shown with its name, no home or targets.
        /// </summary>
        public void ResetScene()
        {
            foreach (MissileTrail missile in _flying.Values)
                _missilePool.Release(missile);
            _flying.Clear();
            foreach (MissileTrail missile in _fading)
                _missilePool.Release(missile);
            _fading.Clear();
            _tracker.Reset();
            _scene = null;
            foreach (GlobeEffect effect in _effectRoot.GetComponentsInChildren<GlobeEffect>())
                effect.Stop();
            foreach (CityMarker city in _cities)
                city.SetState(shown: true, alive: true, home: false, targetable: false, city.Name);
        }

        /// <summary>
        /// The city under <paramref name="screenPosition"/> (in pixels, from the bottom left) that a tap can pick, by a
        /// raycast against the cities' tap targets, the only colliders in the scene. Only a shown, surviving city on the
        /// near side of the globe counts.
        /// </summary>
        public bool TryPickCity(Vector2 screenPosition, out int cityId)
        {
            cityId = -1;
            if (!Physics.Raycast(_camera.ScreenPointToRay(screenPosition), out RaycastHit hit, _camera.farClipPlane, ~0, QueryTriggerInteraction.Collide))
                return false;
            CityMarker city = hit.collider.GetComponentInParent<CityMarker>();
            if (city == null || !city.CanBePicked(_camera.transform.position))
                return false;
            cityId = city.Id;
            return true;
        }

        /// <summary>A city's position on the screen in pixels from the bottom left, or null when it is hidden or behind the globe.</summary>
        public Vector2? GetCityScreenPosition(int cityId)
        {
            CityMarker city = _cities[cityId];
            if (!city.IsShown || Vector3.Dot(city.Normal, _camera.transform.position.normalized) <= 0)
                return null;
            Vector3 screen = _camera.WorldToScreenPoint(city.transform.position);
            return new Vector2(screen.x, screen.y);
        }

        void PlayEffect(GlobeEffect prefab, Vector3 surfacePosition, float scale, Color tint, uint seed)
        {
            GlobeEffect effect = _effectPools[prefab].Get();
            effect.Play(surfacePosition.normalized * WorldData.Radius * 1.005f, scale, tint, seed);
        }
    }
}
