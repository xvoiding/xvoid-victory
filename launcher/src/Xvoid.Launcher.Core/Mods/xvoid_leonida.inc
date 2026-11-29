// Xvoid edit (not upstream): the LEONIDA-X mod menu on top of the ScriptHook VI trainer.
//
// Install-ScriptHookVI.ps1 copies this next to samples/trainer/trainer.hpp and adds one `#include "xvoid_leonida.inc"` line INSIDE class
// Trainer (after `Ref lastSpawned_{};`), so this is class-scope code: it can use the trainer's own Find, Nearby, Activate, Set, A:: natives
// and the private helpers (SpawnPed, SelectedModel, models_, ...). Four small hooks in the trainer call into it:
//   Register()      -> RegisterLeonida()          registers the new "lx.*" features (category LEONIDA-X)
//   BuildMenu()     -> BuildLeonidaPage(menu)     builds the curated LEONIDA-X menu (it reuses the trainer's own rows by id)
//   plugin OnKey    -> Trainer::XvoidKey()        key presses: hotkeys, no-clip keys, typing in the vehicle search
//   plugin loop     -> XvoidHotkeys(), XvoidTakeDirty()
//
// What is NOT here, because the native table of this build has no name for it (checked 2026-11): relationship levels, the criminal
// profile, skipping missions / checkpoints / cutscenes, taking clothes off, the clothes list. Nothing in this file pretends otherwise.
// Everything below is untested in the game unless a comment says so; the rows whose natives or arguments are guesses are marked
// experimental and stay locked until "Allow experimental features" is on in Settings, like the trainer's own guesses.

public:
    // F4 or F8 is the menu key (the installer sets this to 0x73 when the menu is on F4). The other one is "never wanted".
    static constexpr std::uint32_t kXvoidMenuVk = 0x77;

    // Called from the plugin's key callback (the window's thread): remembers the keys the no-clip needs, queues hotkeys and typed letters.
    static void XvoidKey(std::uint32_t vk, int isDown) {
        XKeyState& k = XK();
        const bool down = isDown != 0;
        switch (vk) {
            case 'W': k.w = down; break;
            case 'S': k.s = down; break;
            case 'A': k.a = down; break;
            case 'D': k.d = down; break;
            case 0x20: k.up = down; break;                                      // Space
            case 0x43: case 0x11: case 0xA2: case 0xA3: k.down = down; break;  // C, Ctrl
            case 0x10: case 0xA0: case 0xA1: k.fast = down; break;             // Shift
            default: break;
        }
        if (!down) return;
        const bool fkey = vk >= 0x73 && vk <= 0x7B;  // F4 .. F12
        const bool typed = k.search.load() && ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9') || vk == 0x20 || vk == 0x2E);
        if (!fkey && !typed) return;
        std::lock_guard<std::mutex> lock(k.mu);
        if (k.pressed.size() < 64) k.pressed.push_back(vk);
    }

    // Once per frame, after Tick(), from the script fiber.
    void XvoidHotkeys(bool menuOpen) {
        if (!xl_.loaded && !modelFile_.empty()) XLoad();
        std::vector<std::uint32_t> keys;
        {
            XKeyState& k = XK();
            std::lock_guard<std::mutex> lock(k.mu);
            keys.swap(k.pressed);
        }
        Feature* hk = Find("lx.hotkeys");
        for (std::uint32_t vk : keys) {
            if (vk >= 0x73 && vk <= 0x7B) {
                if (vk == kXvoidMenuVk || (hk && !hk->on) || !Valid(ctx_.ped)) continue;
                std::uint32_t& at = xl_.hotAt[vk - 0x73];
                if (at != 0 && ctx_.nowMs - at < 350) continue;  // held keys repeat
                at = ctx_.nowMs ? ctx_.nowMs : 1;
                XHot(vk);
            } else if (menuOpen) {
                XSearchKey(vk);
            }
        }
        XCompanionStep();
        if (settings.showStatus) {
            std::string extra;
            if (XK().search.load() && menuOpen) {
                Feature* m = Find("spawn.model");
                extra = "SEARCH: " + (xl_.query.empty() ? std::string("(type letters, Delete clears)") : xl_.query);
                if (!xl_.query.empty() && m && m->i >= 0 && m->i < static_cast<int>(m->options.size()) && xl_.matched)
                    extra += "  >  " + m->options[static_cast<std::size_t>(m->i)];
                else if (!xl_.query.empty())
                    extra += "  >  no match";
            } else if (ctx_.nowMs < xl_.noticeUntil) {
                extra = xl_.notice;
            }
            if (!extra.empty()) status_ = status_.empty() ? extra : status_ + "   |   " + extra;
        }
    }

    // True once after something the menu shows changed (a new model, character or outfit), so the plugin rebuilds the menu.
    bool XvoidTakeDirty() {
        bool d = xl_.dirty;
        xl_.dirty = false;
        return d;
    }

private:
    struct XKeyState {
        std::atomic<bool> w{false}, s{false}, a{false}, d{false}, up{false}, down{false}, fast{false}, search{false};
        std::mutex mu;
        std::vector<std::uint32_t> pressed;
    };
    static XKeyState& XK() {
        static XKeyState k;
        return k;
    }

    struct XLook {
        std::string name;
        ModelKey model = 0;
        std::uint32_t chr = 0;  // story character hash, 0 for a saved person
    };
    struct XState {
        std::vector<XLook> looks;
        std::vector<std::pair<std::uint32_t, std::uint32_t>> outfits;  // character hash, outfit hash
        bool loaded = false, dirty = false, swapped = false, matched = false, noNpcOn = false, companionPending = false;
        ModelKey self = 0;
        std::uint32_t curChr = 0;
        float camMax = 0.0f;
        int hp = 0;
        std::uint32_t fallUntil = 0, lastCollect = 0, noticeUntil = 0, companionUntil = 0;
        std::uint32_t hotAt[9] = {};
        std::string notice, query;
        Ref companionBefore{};
    } xl_;

    // ---------------------------------------------------------------- small helpers
    void XSay(const std::string& what) {
        xl_.notice = what;
        xl_.noticeUntil = ctx_.nowMs + 2500;
        Log("trainer: leonida: " + what);
    }
    static std::string XLower(std::string s) {
        for (char& ch : s)
            if (ch >= 'A' && ch <= 'Z') ch = static_cast<char>(ch - 'A' + 'a');
        return s;
    }
    static std::string XHex32(std::uint32_t v) {
        char b[16];
        std::snprintf(b, sizeof(b), "0x%08X", v);
        return b;
    }
    static std::string XHex64(std::uint64_t v) {
        char b[24];
        std::snprintf(b, sizeof(b), "0x%016llX", static_cast<unsigned long long>(v));
        return b;
    }
    static std::string XCharName(std::uint32_t chr) {
        if (chr == 0x072B3FF4u) return "Jason";
        if (chr == 0xD058819Fu) return "Lucia";
        for (const auto& h : kCharacters) {
            if (h.hash != chr || !h.name || !h.name[0] || (h.name[0] == '0' && h.name[1] == 'x')) continue;
            std::string n = h.name;
            if (n[0] >= 'a' && n[0] <= 'z') n[0] = static_cast<char>(n[0] - 'a' + 'A');
            return n;
        }
        return XHex32(chr);
    }
    // The camera's look direction. GTA VI's heading is in radians, nobody has checked the camera rotation: if its yaw ever goes beyond
    // what radians can reach (6.4) it is read as degrees. Same Euler convention as the trainer's own no-clip (a guess).
    Vec3 XCamDir() {
        Vec3 rot = A::GET_GAMEPLAY_CAM_ROT(2);
        xl_.camMax = std::max(xl_.camMax, std::fabs(rot.z));
        const float k = xl_.camMax > 6.4f ? kDegToRad : 1.0f;
        const float yaw = rot.z * k, pitch = rot.x * k;
        return V(-std::sin(yaw) * std::cos(pitch), std::cos(yaw) * std::cos(pitch), std::sin(pitch));
    }

    // ---------------------------------------------------------------- saved looks, learned outfits (shvi\xvoid_leonida.txt)
    std::string XPath() const {
        std::size_t k = modelFile_.find_last_of("\\/");
        return k == std::string::npos ? std::string() : modelFile_.substr(0, k + 1) + "xvoid_leonida.txt";
    }
    void XSeed() {
        xl_.looks.push_back({"Jason", 0, 0x072B3FF4u});
        xl_.looks.push_back({"Lucia", 0, 0xD058819Fu});
    }
    void XLoad() {
        xl_.loaded = true;
        const std::string path = XPath();
        if (path.empty()) return;
        std::FILE* f = std::fopen(path.c_str(), "r");
        if (!f) return;
        char line[320];
        while (std::fgets(line, sizeof(line), f)) {
            char name[128] = {};
            unsigned long long model = 0;
            unsigned chr = 0, outfit = 0;
            if (std::sscanf(line, "look|%127[^|]|%llx|%x", name, &model, &chr) == 3) {
                bool found = false;
                for (XLook& l : xl_.looks)
                    if ((chr && l.chr == chr) || (!chr && l.name == name)) { if (model) l.model = model; found = true; break; }
                if (!found) xl_.looks.push_back({name, model, chr});
            } else if (std::sscanf(line, "outfit|%x|%x", &chr, &outfit) == 2) {
                auto e = std::make_pair(static_cast<std::uint32_t>(chr), static_cast<std::uint32_t>(outfit));
                if (std::find(xl_.outfits.begin(), xl_.outfits.end(), e) == xl_.outfits.end()) xl_.outfits.push_back(e);
            }
        }
        std::fclose(f);
        xl_.dirty = true;
        char b[96];
        std::snprintf(b, sizeof(b), "trainer: leonida: %zu look(s) and %zu outfit(s) loaded", xl_.looks.size(), xl_.outfits.size());
        Log(b);
    }
    void XSave() {
        const std::string path = XPath();
        if (path.empty()) return;
        std::FILE* f = std::fopen(path.c_str(), "w");
        if (!f) return;
        for (const XLook& l : xl_.looks)
            if (l.model) std::fprintf(f, "look|%s|%llx|%x\n", l.name.c_str(), static_cast<unsigned long long>(l.model), l.chr);
        for (const auto& o : xl_.outfits) std::fprintf(f, "outfit|%x|%x\n", o.first, o.second);
        std::fclose(f);
    }
    void XLearn(std::uint32_t chr, ModelKey model) {
        if (!chr || !model) return;
        for (XLook& l : xl_.looks) {
            if (l.chr != chr) continue;
            if (l.model != model) {
                l.model = model;
                xl_.dirty = true;
                XSave();
            }
            return;
        }
        xl_.looks.push_back({XCharName(chr), model, chr});
        xl_.dirty = true;
        XSave();
    }
    void XLearnOutfit(std::uint32_t chr, std::uint32_t outfit) {
        if (!chr || !outfit) return;
        auto e = std::make_pair(chr, outfit);
        if (std::find(xl_.outfits.begin(), xl_.outfits.end(), e) != xl_.outfits.end()) return;
        xl_.outfits.push_back(e);
        xl_.dirty = true;
        XSave();
    }
    std::vector<std::uint32_t> XOutfitsOf(std::uint32_t chr) const {
        std::vector<std::uint32_t> v;
        for (const auto& o : xl_.outfits)
            if (o.first == chr) v.push_back(o.second);
        return v;
    }

    // ---------------------------------------------------------------- changing the player's model (the sequence of "player.model")
    bool XSetModel(ModelKey model) {
        using shvi::invoke;
        using shvi::sdk::EngineHash;
        if (!model || !ModelQuery("IS_MODEL_VALID", model)) { Log("trainer: leonida: model not valid (models are 64-bit keys)"); return false; }
        invoke<void>(EngineHash("REQUEST_MODEL"), model, false);
        for (int i = 0; i < 200 && !ModelQuery("HAS_MODEL_LOADED", model); ++i) shvi::wait(0);
        const bool ok = ModelQuery("HAS_MODEL_LOADED", model);
        if (ok) invoke<void>(EngineHash("SET_PLAYER_MODEL"), A::GET_PLAYER_INDEX(), model, false);
        invoke<void>(EngineHash("SET_MODEL_AS_NO_LONGER_NEEDED"), model);
        return ok;
    }
    // A story character the menu has not seen yet: spawn it the way "Spawn that story character" does, read its model, send it away.
    ModelKey XFetchCharacterModel(std::uint32_t chr) {
        if (!settings.allowExperimental || !exists_("_CREATE_PERSISTENT_CHARACTER") || !exists_("_FORCE_SPAWN_PERSCHAR") ||
            !exists_("_GET_PERSCHAR_PED_INDEX"))
            return 0;
        Ref pc = A::_CREATE_PERSISTENT_CHARACTER(chr);
        if (!Valid(pc)) return 0;
        A::_FORCE_SPAWN_PERSCHAR(pc);
        Ref ped = A::_GET_PERSCHAR_PED_INDEX(pc);
        ModelKey m = Valid(ped) ? ModelOf(ped) : 0;
        if (exists_("_FORCE_DESPAWN_PERSCHAR")) A::_FORCE_DESPAWN_PERSCHAR(pc);
        if (m) XLearn(chr, m);
        return m;
    }

    // ---------------------------------------------------------------- hotkeys
    void XRun(const char* id, const char* what) {
        Feature* f = Find(id);
        if (f && Activate(*f)) XSay(what);
        else XSay(std::string(what) + ": not available (see the log)");
    }
    void XToggle(const char* id, const char* what) {
        Feature* f = Find(id);
        if (!f) { XSay(std::string(what) + ": not available"); return; }
        const bool want = !f->on;
        if (Set(id, want) && f->on == want) XSay(std::string(what) + (want ? " ON" : " OFF"));
        else XSay(std::string(what) + ": not available (see the log)");
    }
    void XHot(std::uint32_t vk) {
        const std::uint32_t neverVk = kXvoidMenuVk == 0x77 ? 0x73u : 0x77u;  // F8 is the menu key, so "never wanted" moves to F4
        if (vk == neverVk) { XToggle("player.neverwanted", "Never wanted"); return; }
        switch (vk) {
            case 0x74: XRun("spawn.vehicle", "Vehicle spawned"); break;
            case 0x75: XRun("weapon.giveall", "Every weapon given"); break;
            case 0x76: XRun("player.clearwanted", "Wanted level cleared"); break;
            case 0x78: XToggle("player.god", "God mode"); break;
            case 0x79: XRun("lx.companion", "Companion"); break;
            case 0x7A: XRun("spawn.object", "Prop placed"); break;
            case 0x7B: XRun("lx.inspect", "Entity inspector written to the log"); break;
            default: break;
        }
    }

    // ---------------------------------------------------------------- vehicle search: typed letters pick the first model that contains them
    void XSearchKey(std::uint32_t vk) {
        Feature* m = Find("spawn.model");
        if (!m || !XK().search.load()) return;
        if (vk == 0x2E) xl_.query.clear();
        else if (xl_.query.size() < 24) xl_.query.push_back(static_cast<char>(vk));
        xl_.matched = false;
        if (xl_.query.empty()) return;
        const std::string q = XLower(xl_.query);
        for (std::size_t i = 0; i < m->options.size(); ++i) {
            if (XLower(m->options[i]).find(q) == std::string::npos) continue;
            m->i = static_cast<int>(i);
            xl_.matched = true;
            return;
        }
    }

    // ---------------------------------------------------------------- companion: the spawned ped is told to follow once its reference arrives
    void XCompanionStep() {
        if (!xl_.companionPending) return;
        if (ctx_.nowMs > xl_.companionUntil) { xl_.companionPending = false; return; }
        if (!Valid(lastSpawned_) || Same(lastSpawned_, xl_.companionBefore) || !Valid(ctx_.ped)) return;
        Ref ped = lastSpawned_;
        xl_.companionPending = false;
        A::SET_PED_RELATIONSHIP_GROUP_HASH(ped, A::GET_PED_RELATIONSHIP_GROUP_HASH(ctx_.ped));
        // Argument meaning is GTA V's: offset behind the player, walk speed, no timeout, stop within 1.5 m, keep following.
        A::TASK_FOLLOW_TO_OFFSET_OF_ENTITY(ped, ctx_.ped, V(0.0f, -1.5f, 0.0f), 2.0f, -1, 1.5f, true, false, false, false, false);
        A::SET_PED_KEEP_TASK(ped, true);
        XSay("Companion spawned and told to follow");
    }

    // ---------------------------------------------------------------- the rows
    void RegisterLeonida() {
        using C = Category;
        const Ref none{};
        XSeed();

        // ---- Player
        auto proofs = [this](Ctx& c, Feature&) {
            const int mask = (Find("lx.bulletproof")->on ? 1 : 0) | (Find("lx.fireproof")->on ? 2 : 0) | (Find("lx.explosionproof")->on ? 4 : 0);
            A::SET_ENTITY_PROOFS(c.ped, mask, mask != 0);
        };
        // VI takes a bit set here and which bit is which is not known ("player.proofs" says the same): bit 0 bullets, 1 fire, 2 explosions
        // is GTA V's order. Experimental because of that.
        Toggle(C::Leonida, "lx.bulletproof", "Bulletproof", {"SET_ENTITY_PROOFS"}, Hold::Interval, proofs).guess = true;
        Toggle(C::Leonida, "lx.fireproof", "Fireproof", {"SET_ENTITY_PROOFS"}, Hold::Interval, proofs).guess = true;
        Toggle(C::Leonida, "lx.explosionproof", "Explosion-proof", {"SET_ENTITY_PROOFS"}, Hold::Interval, proofs).guess = true;

        // No fall damage: health is remembered while the player is not falling, and put back if it dropped during a fall and for a moment after.
        Toggle(C::Leonida, "lx.nofall", "No fall damage", {"IS_PED_FALLING", "GET_ENTITY_HEALTH", "SET_ENTITY_HEALTH"}, Hold::Frame,
               [this, none](Ctx& c, Feature& f) {
                   if (!f.on) return;
                   const int h = A::GET_ENTITY_HEALTH(c.ped);
                   if (A::IS_PED_FALLING(c.ped)) xl_.fallUntil = c.nowMs + 1500;
                   if (c.nowMs < xl_.fallUntil) {
                       if (xl_.hp > 0 && h < xl_.hp) A::SET_ENTITY_HEALTH(c.ped, xl_.hp, none, false, false);
                   } else {
                       xl_.hp = h;
                   }
               });

        // No-clip: flies where the camera looks. W/S forward and back, A/D sideways, Space up, C or Ctrl down, Shift faster.
        Toggle(C::Leonida, "lx.noclip", "No-clip: fly where the camera looks",
               {"FREEZE_ENTITY_POSITION", "SET_ENTITY_COORDS", "GET_ENTITY_COORDS", "GET_GAMEPLAY_CAM_ROT"}, Hold::Frame, [this](Ctx& c, Feature& f) {
                   Ref t = c.Target();
                   A::FREEZE_ENTITY_POSITION(t, f.on);
                   if (!f.on) return;
                   XKeyState& k = XK();
                   const float fwd = (k.w ? 1.0f : 0.0f) - (k.s ? 1.0f : 0.0f), side = (k.d ? 1.0f : 0.0f) - (k.a ? 1.0f : 0.0f),
                               vert = (k.up ? 1.0f : 0.0f) - (k.down ? 1.0f : 0.0f);
                   if (fwd == 0.0f && side == 0.0f && vert == 0.0f) return;
                   const float step = (k.fast ? 40.0f : 10.0f) * c.dt;
                   const Vec3 dir = XCamDir();
                   const Vec3 right = V(dir.y, -dir.x, 0.0f);  // 90 degrees clockwise of the look direction, level
                   const float len = std::sqrt(right.x * right.x + right.y * right.y);
                   Vec3 p = A::GET_ENTITY_COORDS(t, true);
                   p = Add(p, Mul(dir, fwd * step));
                   if (len > 0.0001f) p = Add(p, Mul(right, side * step / len));
                   p.z += vert * step;
                   MoveTo(c, p);
               })
            .guess = true;  // camera rotation order 2 and the Euler convention are GTA V's (the trainer's own no-clip says the same)

        // ---- Character
        {
            Feature& lf = Toggle(C::Leonida, "lx.learn", "Learn who I am playing (for Play as)", {"VI_GET_PLAYER_CHARACTER_HASH", "GET_PLAYER_INDEX", "GET_ENTITY_MODEL"},
                                 Hold::Interval, [this](Ctx& c, Feature& f) {
                                     if (!f.on || xl_.swapped) return;
                                     const std::uint32_t chr = static_cast<std::uint32_t>(A::VI_GET_PLAYER_CHARACTER_HASH(A::GET_PLAYER_INDEX()));
                                     const ModelKey m = ModelOf(c.ped);
                                     if (chr) xl_.curChr = chr;
                                     if (!chr || !m) return;
                                     xl_.self = m;
                                     XLearn(chr, m);
                                 });
            lf.on = true;
        }
        ChoiceList(C::Leonida, "lx.playas", "Play as", {}, {"Jason", "Lucia"}, [](Ctx&, Feature&) {});
        const std::vector<const char*> modelNeeds = {"SET_PLAYER_MODEL", "GET_PLAYER_INDEX", "REQUEST_MODEL", "HAS_MODEL_LOADED", "IS_MODEL_VALID", "SET_MODEL_AS_NO_LONGER_NEEDED"};
        Action(C::Leonida, "lx.playasgo", "Play as the one picked above", modelNeeds, [this](Ctx&, Feature&) {
            Feature* p = Find("lx.playas");
            if (!p || p->i < 0 || p->i >= static_cast<int>(xl_.looks.size())) { XSay("Play as: nothing picked"); return; }
            const XLook look = xl_.looks[static_cast<std::size_t>(p->i)];
            ModelKey m = look.model;
            if (!m && look.chr) m = XFetchCharacterModel(look.chr);
            if (!m) { XSay(look.name + " has not been seen yet: play as them once, or allow experimental features"); return; }
            if (XSetModel(m)) { xl_.swapped = true; XSay("Playing as " + look.name); }
            else XSay("Could not change to " + look.name + " (see the log)");
        }).guess = true;  // GTA V's sequence, like "Change player model"
        Action(C::Leonida, "lx.back", "Back to yourself", modelNeeds, [this](Ctx&, Feature&) {
            ModelKey m = xl_.self;
            if (!m && xl_.curChr)
                for (const XLook& l : xl_.looks)
                    if (l.chr == xl_.curChr) m = l.model;
            if (!m) { XSay("Back to yourself: the menu has not seen your own model yet"); return; }
            if (XSetModel(m)) { xl_.swapped = false; XSay("Back to yourself"); }
            else XSay("Could not change back (see the log)");
        }).guess = true;
        Action(C::Leonida, "lx.saveperson", "Save the person nearest me", {"GET_ENTITY_MODEL", "GET_ENTITY_COORDS"}, [this](Ctx& c, Feature&) {
            auto near = Nearby(c, SHVI_ENTITY_PED, 30.0f, true);
            if (near.empty()) { XSay("Save person: nobody within 30 m"); return; }
            const ModelKey m = ModelOf(near.front());
            if (!m) { XSay("Save person: could not read the model"); return; }
            for (const XLook& l : xl_.looks)
                if (l.model == m) { XSay("Already saved as " + l.name); return; }
            int n = 1;
            for (const XLook& l : xl_.looks)
                if (!l.chr) ++n;
            xl_.looks.push_back({"Person " + std::to_string(n), m, 0});
            xl_.dirty = true;
            XSave();
            XSay("Saved " + XHex64(m) + " as Person " + std::to_string(n));
        });
        // Outfits: the game keeps one outfit hash per story character; this learns the ones it shows while you play and puts them back.
        // The two natives are the guide's (RDR2-style) and unconfirmed in this build, so this stays experimental. Whether a changed
        // outfit shows at once or when the character next spawns is not known.
        {
            Feature& of = Toggle(C::Leonida, "lx.outfitlearn", "Learn outfits (while I play)", {"VI_GET_PLAYER_CHARACTER_HASH", "GET_PLAYER_INDEX", "_GET_PERSCHAR_OUTFIT"},
                                 Hold::Interval, [this](Ctx&, Feature& f) {
                                     if (!f.on) return;
                                     const std::uint32_t chr = static_cast<std::uint32_t>(A::VI_GET_PLAYER_CHARACTER_HASH(A::GET_PLAYER_INDEX()));
                                     if (chr) XLearnOutfit(chr, A::_GET_PERSCHAR_OUTFIT(chr));
                                 });
            of.on = true;
        }
        ChoiceList(C::Leonida, "lx.outfit", "Outfit (this character)", {}, {"(none seen yet)"}, [](Ctx&, Feature&) {});
        Action(C::Leonida, "lx.outfitgo", "Wear the outfit picked above", {"VI_GET_PLAYER_CHARACTER_HASH", "GET_PLAYER_INDEX", "_SET_PERSCHAR_OUTFIT"}, [this](Ctx&, Feature&) {
            const std::uint32_t chr = static_cast<std::uint32_t>(A::VI_GET_PLAYER_CHARACTER_HASH(A::GET_PLAYER_INDEX()));
            const std::vector<std::uint32_t> list = XOutfitsOf(chr);
            Feature* p = Find("lx.outfit");
            if (!chr || !p || p->i < 0 || p->i >= static_cast<int>(list.size())) { XSay("Outfit: none picked or none seen yet"); return; }
            A::_SET_PERSCHAR_OUTFIT(chr, list[static_cast<std::size_t>(p->i)]);
            XSay("Outfit " + XHex32(list[static_cast<std::size_t>(p->i)]) + " asked for");
        });

        // ---- Vehicle
        Toggle(C::Leonida, "lx.search", "Search the list: type to filter", {}, Hold::None, [this](Ctx&, Feature& f) {
            XK().search = f.on;
            xl_.query.clear();
            xl_.matched = false;
        });
        {
            Feature& af = Toggle(C::Leonida, "lx.autocollect", "Add every vehicle I see to the list", {"GET_ENTITY_MODEL"}, Hold::Interval,
                                 [this](Ctx& c, Feature& f) {
                                     if (!f.on || c.nowMs - xl_.lastCollect < 4000) return;
                                     xl_.lastCollect = c.nowMs;
                                     Feature* m = Find("spawn.model");
                                     if (!m || models_.size() >= 4000) return;
                                     std::vector<Ref> buf(512);
                                     int n = shvi::world_get_all(SHVI_ENTITY_VEHICLE, buf.data(), static_cast<int>(buf.size()));
                                     if (n <= 0) return;
                                     n = std::min<int>(n, static_cast<int>(buf.size()));
                                     int added = 0;
                                     for (int i = 0; i < n; ++i) {
                                         if (!Valid(buf[static_cast<std::size_t>(i)])) continue;
                                         const ModelKey key = ModelOf(buf[static_cast<std::size_t>(i)]);
                                         if (!key || std::find(models_.begin(), models_.end(), key) != models_.end()) continue;
                                         if (models_.empty()) m->options.clear();
                                         const std::string e = XHex64(key);
                                         models_.push_back(key);
                                         m->options.push_back(e);
                                         if (!modelFile_.empty())
                                             if (std::FILE* fp = std::fopen(modelFile_.c_str(), "a")) { std::fprintf(fp, "%s\n", e.c_str()); std::fclose(fp); }
                                         ++added;
                                     }
                                     if (!added) return;
                                     if (m->i < 0 || m->i >= static_cast<int>(m->options.size())) m->i = 0;
                                     xl_.dirty = true;
                                     char b[96];
                                     std::snprintf(b, sizeof(b), "trainer: leonida: %d new vehicle model(s) listed, %zu in total", added, models_.size());
                                     Log(b);
                                 });
            af.on = true;
        }
        Action(C::Leonida, "lx.repairclean", "Repair & clean",
               {"SET_VEHICLE_FIXED", "SET_VEHICLE_ENGINE_HEALTH", "SET_VEHICLE_BODY_HEALTH", "SET_VEHICLE_PETROL_TANK_HEALTH", "SET_VEHICLE_DIRT_LEVEL"},
               [this](Ctx&, Feature&) {
                   Activate("veh.repair");  // the trainer's own two rows, which only act inside a vehicle
                   Activate("veh.clean");
               });

        // ---- World
        ChoiceList(C::Leonida, "lx.time", "Time of day", {"SET_CLOCK_TIME"}, {"Morning 08:00", "Noon 12:00", "Evening 18:00", "Night 23:00"},
                   [](Ctx&, Feature& f) {
                       static const int hours[] = {8, 12, 18, 23};
                       A::SET_CLOCK_TIME(hours[f.i < 0 || f.i > 3 ? 0 : f.i], 0, 0, false);
                   });
        // No NPCs: every density multiplier at zero each frame; the people and cars already around are cleared once when it is switched on.
        Toggle(C::Leonida, "lx.nonpcs", "No NPCs: no traffic, no parked cars, no people",
               {"SET_PED_DENSITY_MULTIPLIER_THIS_FRAME", "SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME", "SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME",
                "SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME", "SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME", "CLEAR_AREA", "GET_ENTITY_COORDS"},
               Hold::Frame, [this](Ctx& c, Feature& f) {
                   if (!f.on) { xl_.noNpcOn = false; return; }
                   A::SET_PED_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
                   A::SET_SCENARIO_PED_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
                   A::SET_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
                   A::SET_RANDOM_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
                   A::SET_PARKED_VEHICLE_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
                   static const bool ambient = exists_("_SET_AMBIENT_PED_DENSITY_MULTIPLIER_THIS_FRAME");
                   if (ambient) A::_SET_AMBIENT_PED_DENSITY_MULTIPLIER_THIS_FRAME(0.0f);
                   if (!xl_.noNpcOn) {
                       xl_.noNpcOn = true;
                       A::CLEAR_AREA(A::GET_ENTITY_COORDS(c.ped, true), 120.0f, 0x0B5C0583);  // the mask "Clear area" uses (confirmed in game)
                   }
               });

        // ---- Hotkeys, entity inspector, companion
        {
            Feature& hf = Toggle(C::Leonida, "lx.hotkeys", "Hotkeys (F4-F12)", {}, Hold::None, [](Ctx&, Feature&) {});
            hf.on = true;
        }
        Action(C::Leonida, "lx.inspect", "Entity inspector (writes to the log)", {"GET_ENTITY_COORDS", "GET_ENTITY_MODEL", "GET_ENTITY_HEALTH"}, [this](Ctx& c, Feature&) {
            const Vec3 me = A::GET_ENTITY_COORDS(c.ped, true);
            const bool haveCam = exists_("GET_GAMEPLAY_CAM_ROT");
            const Vec3 dir = haveCam ? XCamDir() : V(0.0f, 0.0f, 0.0f);
            const std::uint32_t kinds[3] = {SHVI_ENTITY_PED, SHVI_ENTITY_VEHICLE, SHVI_ENTITY_OBJECT};
            const char* const names[3] = {"ped", "vehicle", "object"};
            int counts[3] = {};
            Ref aimed{};
            float aimedDot = 0.97f;
            std::vector<std::pair<int, Ref>> shown;
            for (int k = 0; k < 3; ++k) {
                auto list = Nearby(c, kinds[k], 40.0f, true);
                counts[k] = static_cast<int>(list.size());
                for (std::size_t i = 0; i < list.size(); ++i) {
                    if (i < 8) shown.emplace_back(k, list[i]);
                    if (!haveCam) continue;
                    const Vec3 at = A::GET_ENTITY_COORDS(list[i], false);
                    const float d = std::sqrt(Dist2(at, me));
                    if (d < 0.5f || d > 60.0f) continue;
                    const float dot = ((at.x - me.x) * dir.x + (at.y - me.y) * dir.y + (at.z - me.z) * dir.z) / d;
                    if (dot > aimedDot) { aimedDot = dot; aimed = list[i]; }
                }
            }
            for (const auto& s : shown) {
                const Vec3 at = A::GET_ENTITY_COORDS(s.second, false);
                char b[256];
                std::snprintf(b, sizeof(b), "trainer: inspect %s %llX:%llX model 0x%016llX at %.1f %.1f %.1f (%.1f m) health %d%s", names[s.first],
                              static_cast<unsigned long long>(s.second.lo), static_cast<unsigned long long>(s.second.hi),
                              static_cast<unsigned long long>(ModelOf(s.second)), at.x, at.y, at.z, std::sqrt(Dist2(at, me)),
                              A::GET_ENTITY_HEALTH(s.second), Valid(aimed) && Same(aimed, s.second) ? "  <- crosshair" : "");
                Log(b);
            }
            char b[160];
            std::snprintf(b, sizeof(b), "trainer: inspect: %d peds, %d vehicles, %d objects within 40 m (the nearest 8 of each are listed)", counts[0], counts[1], counts[2]);
            Log(b);
        });
        { Feature& cf = Action(C::Leonida, "lx.companion", "Spawn a companion who follows me",
                               {"GET_ENTITY_COORDS", "GET_ENTITY_FORWARD_VECTOR", "GET_ENTITY_HEADING", "GET_ENTITY_MODEL", "TASK_FOLLOW_TO_OFFSET_OF_ENTITY",
                                "SET_PED_RELATIONSHIP_GROUP_HASH", "GET_PED_RELATIONSHIP_GROUP_HASH", "SET_PED_KEEP_TASK"},
                               [this](Ctx& c, Feature&) {
                                   ModelKey m = 0;
                                   Feature* p = Find("lx.playas");
                                   if (p && p->i >= 0 && p->i < static_cast<int>(xl_.looks.size())) m = xl_.looks[static_cast<std::size_t>(p->i)].model;
                                   if (!m || m == ModelOf(c.ped)) m = SelectedModel();
                                   if (!m) { XSay("Companion: pick a Play as entry that has been seen, or a model in the list"); return; }
                                   xl_.companionBefore = lastSpawned_;
                                   xl_.companionPending = true;
                                   xl_.companionUntil = c.nowMs + 20000;
                                   SpawnPed(c, m);
                               });
          cf.scriptCall = true;
          cf.guess = true; }  // the follow task's arguments are GTA V's meaning in a longer list: a guess
    }

    // ---------------------------------------------------------------- the curated menu
    void XRow(shvi::ui::Page& p, const char* id, const char* note = nullptr) {
        Feature* fp = Find(id);
        if (!fp) return;
        Feature& f = *fp;
        switch (f.kind) {
            case Kind::Action: p.Button(f.label, [this, fp] { Activate(*fp); }); break;
            case Kind::Toggle: p.Toggle(f.label, &f.on, [this, fp] { Activate(*fp); }); break;
            case Kind::Int: p.Int(f.label, &f.i, f.imin, f.imax, f.istep, [this, fp] { Activate(*fp); }); break;
            case Kind::Float: p.Float(f.label, &f.f, f.fmin, f.fmax, f.fstep, 2, [this, fp] { Activate(*fp); }); break;
            case Kind::Choice: p.Choice(f.label, &f.i, f.options, [this, fp] { Activate(*fp); }); break;
        }
        std::string tag = Tag(f);
        if (!tag.empty()) p.Tag(tag, TagColor(f));
        std::string hint = Hint(f);
        if (hint.empty() && note) hint = note;
        p.Hint(hint).Dim(!Usable(f));
    }

    void BuildLeonidaPage(shvi::ui::Menu& menu) {
        using shvi::ui::Page;
        // The lists that change while you play.
        if (Feature* pf = Find("lx.playas")) {
            pf->options.clear();
            for (const XLook& l : xl_.looks) pf->options.push_back(l.model ? l.name : l.name + " (not seen yet)");
            if (pf->options.empty()) pf->options.emplace_back("(nobody)");
            if (pf->i < 0 || pf->i >= static_cast<int>(pf->options.size())) pf->i = 0;
        }
        if (Feature* of = Find("lx.outfit")) {
            of->options.clear();
            int n = 0;
            for (std::uint32_t o : XOutfitsOf(xl_.curChr)) of->options.push_back("Outfit " + std::to_string(++n) + "  " + XHex32(o));
            if (of->options.empty()) of->options.emplace_back("(none seen yet)");
            if (of->i < 0 || of->i >= static_cast<int>(of->options.size())) of->i = 0;
        }

        Page& home = menu.AddPage("LEONIDA-X");
        Page& player = menu.AddPage("PLAYER");
        Page& character = menu.AddPage("CHARACTER");
        Page& vehicle = menu.AddPage("VEHICLE");
        Page& weapons = menu.AddPage("WEAPONS");
        Page& world = menu.AddPage("WORLD");
        Page& keys = menu.AddPage("HOTKEYS");
        menu.Root().Submenu("LEONIDA-X", home).Hint("The mod menu: player, character, vehicle, weapons, world, hotkeys");
        home.Submenu("Player", player).Hint("Heal, god mode, proofs, no-clip, stamina, fast run")
            .Submenu("Character", character).Hint("Play as Jason or Lucia, save the person next to you, outfits")
            .Submenu("Vehicle", vehicle).Hint("Spawn from a list you can search, repair, flip, boost")
            .Submenu("Weapons", weapons).Hint("Pick a weapon to carry, give every weapon, infinite ammo")
            .Submenu("World", world).Hint("Waypoint, time, weather, slow motion, clear area, no NPCs")
            .Submenu("Hotkeys", keys).Hint("F4-F12 do these without opening the menu");
        home.Section("Unconfirmed rows")
            .Toggle("Allow experimental rows", &settings.allowExperimental)
            .Hint("Needed for no-clip, proofs, Play as, outfits, companion, No NPCs: their natives or arguments are guesses");

        player.Section("Health");
        XRow(player, "player.heal");
        XRow(player, "player.god", "Invincible");
        XRow(player, "lx.bulletproof");
        XRow(player, "lx.fireproof");
        XRow(player, "lx.explosionproof");
        XRow(player, "lx.nofall", "Health is put back after a fall");
        XRow(player, "player.noragdoll");
        player.Section("Abilities");
        XRow(player, "weapon.infclip", "Infinite ammo");
        XRow(player, "player.stamina");
        XRow(player, "player.fastrun", "Set the speed with Move rate in the Player category");
        player.Section("Movement");
        XRow(player, "lx.noclip", "W/S/A/D move, Space up, C or Ctrl down, Shift faster");

        character.Section("Play as");
        XRow(character, "lx.playas", "Characters the menu has seen while you played, and the people you saved");
        XRow(character, "lx.playasgo");
        XRow(character, "lx.back");
        XRow(character, "lx.saveperson", "Copies the model of whoever is nearest");
        XRow(character, "lx.learn");
        character.Section("Outfits");
        XRow(character, "lx.outfit");
        XRow(character, "lx.outfitgo");
        XRow(character, "lx.outfitlearn");

        vehicle.Section("Spawn");
        XRow(vehicle, "spawn.model", "The list fills with every vehicle you drive past; add names in trainer_models.txt");
        XRow(vehicle, "lx.search");
        XRow(vehicle, "spawn.vehicle");
        XRow(vehicle, "lx.autocollect");
        vehicle.Section("My vehicle");
        XRow(vehicle, "lx.repairclean");
        XRow(vehicle, "veh.flip", "Flip upright");
        XRow(vehicle, "veh.boost");
        XRow(vehicle, "veh.god", "Invincible vehicle");
        XRow(vehicle, "veh.engine", "Engine on/off");
        XRow(vehicle, "veh.power", "More power");
        XRow(vehicle, "player.launch", "Launch yourself");

        weapons.Section("Weapons");
        XRow(weapons, "weapon.equip", "Pick any weapon to carry");
        XRow(weapons, "weapon.giveall");
        XRow(weapons, "weapon.infclip", "Infinite ammo");

        world.Section("Teleport");
        XRow(world, "tp.waypoint");
        world.Section("Time");
        XRow(world, "lx.time");
        XRow(world, "time.pause", "Freeze time");
        XRow(world, "time.scale", "Slow motion: set the speed, then Hold game speed");
        XRow(world, "time.holdscale");
        world.Section("Weather");
        XRow(world, "weather.type");
        XRow(world, "weather.hold");
        XRow(world, "weather.clear", "Back to natural weather");
        world.Section("Population");
        XRow(world, "lx.nonpcs");
        XRow(world, "world.radius");
        XRow(world, "world.cleararea", "Removes traffic and people around you");

        const std::uint32_t neverVk = kXvoidMenuVk == 0x77 ? 0x73u : 0x77u;
        keys.Section("Keys (menu closed or open)");
        XRow(keys, "lx.hotkeys");
        keys.Button("F5   Spawn vehicle", [this] { XHot(0x74); })
            .Button("F6   Give every weapon", [this] { XHot(0x75); })
            .Button("F7   Clear wanted level", [this] { XHot(0x76); })
            .Button(neverVk == 0x73 ? "F4   Never wanted (F8 opens the menu)" : "F8   Never wanted (F4 opens the menu)", [this, neverVk] { XHot(neverVk); })
            .Button("F9   God mode on/off", [this] { XHot(0x78); })
            .Button("F10  Spawn a companion", [this] { XHot(0x79); })
            .Button("F11  Place a prop", [this] { XHot(0x7A); })
            .Button("F12  Entity inspector (log)", [this] { XHot(0x7B); });
        XRow(keys, "lx.companion");
        XRow(keys, "lx.inspect");
        XRow(keys, "spawn.object", "Places the model picked under Vehicle > Spawn");
    }

