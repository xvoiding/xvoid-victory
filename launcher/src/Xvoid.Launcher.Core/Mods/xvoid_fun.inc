// Xvoid edit (not upstream): the FUN rows at the top of the trainer's Weapons page.
//
// Install-ScriptHookVI.ps1 copies this next to samples/trainer/trainer.hpp and adds one `#include "xvoid_fun.inc"` line after the
// weapon features in Register(), so everything below runs inside that function: Toggle/Int/Float, Find, Nearby and Log are the
// trainer's own, and A:: is the generated native table.
//
// What GTA VI's native table does not have: SET_EXPLOSIVE_AMMO_THIS_FRAME, SET_FIRE_AMMO_THIS_FRAME and
// SET_EXPLOSIVE_MELEE_THIS_FRAME (the three one-liners GTA V trainers use), and any "where did my bullet land" native. So these are
// done by hand, with natives the table does name:
//   Bullets: on each shot, work out where it went and put an explosion there. First choice is a ped or vehicle that sits on the
//            line of the camera (an explosion at its position); then a bullet impact found by stepping along that line; last, a
//            point "Aim distance" metres out. Nothing here is a real impact point.
//   Punches: on the start of a melee move, an explosion at the melee target, else the nearest ped within three metres, else a
//            metre and a bit ahead of the player.
//   "Fire" is the same with another explosion type (3 is a molotov in GTA V). The numbers are GTA V's and are not checked against
//   GTA VI: change "Blast type" / "Fire type" if the effect is wrong. What each shot or punch did goes to shvi.log ("trainer: fun ...").
//   Blasts hurt the player too if they land close: turn on Invincible (Player > Health) or lower "Blast strength".
{
    struct Aim {
        Vec3 from{}, dir{};
        Ref target{};
        bool armed = false;
        std::uint32_t at = 0, last = 0;
    };
    struct Punch {
        bool act = false, combat = false;
        std::uint32_t last = 0;
    };
    struct Fun {
        Aim bullets[2];
        Punch punches[2];
        int unitVotes = 0;  // > 0: the camera's rotation is in radians, else degrees (GTA V's)
        int logged = 0;
    };
    auto st = std::make_shared<Fun>();

    // The direction the camera looks in. GTA VI's heading is in radians (the trainer's own comments say so) and nobody has checked the
    // camera's rotation, so each shot compares the player's heading (the player faces where the camera looks when shooting) with the
    // camera's yaw read both ways, and the closer reading wins by vote.
    auto aimOf = [st](const Ctx& c) {
        const float kPi = 3.14159265f, kTwoPi = 6.2831853f;
        Vec3 rot = A::GET_GAMEPLAY_CAM_ROT(2);
        float head = A::GET_ENTITY_HEADING(c.ped);
        auto apart = [kPi, kTwoPi](float a, float b) {
            float d = std::fmod(a - b, kTwoPi);
            if (d > kPi) d -= kTwoPi;
            if (d < -kPi) d += kTwoPi;
            return std::fabs(d);
        };
        float asRadians = apart(rot.z, head), asDegrees = apart(rot.z * kDegToRad, head);
        if (std::fabs(asRadians - asDegrees) > 0.3f) st->unitVotes = std::max(-20, std::min(20, st->unitVotes + (asRadians < asDegrees ? 1 : -1)));
        float k = st->unitVotes > 0 ? 1.0f : kDegToRad;
        float yaw = rot.z * k, pitch = rot.x * k;
        return V(-std::sin(yaw) * std::cos(pitch), std::cos(yaw) * std::cos(pitch), std::sin(pitch));
    };

    // The nearest ped or vehicle that sits on the line from `from` along `dir`, up to `maxT` metres.
    auto pickTarget = [](const Ctx& c, const Vec3& from, const Vec3& dir, float maxT, Ref& out) {
        const std::uint32_t kinds[2] = {SHVI_ENTITY_PED, SHVI_ENTITY_VEHICLE};
        float bestT = maxT;
        for (std::uint32_t kind : kinds) {
            const float width = kind == SHVI_ENTITY_PED ? 1.3f : 3.0f;
            for (const Ref& r : Nearby(c, kind, maxT, true)) {
                Vec3 p = A::GET_ENTITY_COORDS(r, false);
                Vec3 v = V(p.x - from.x, p.y - from.y, p.z - from.z);
                float t = v.x * dir.x + v.y * dir.y + v.z * dir.z;
                if (t < 1.5f || t >= bestT) continue;
                if (v.x * v.x + v.y * v.y + v.z * v.z - t * t > width * width) continue;
                bestT = t;
                out = r;
            }
        }
    };

    auto blast = [this](const Vec3& at, bool fire) {
        A::ADD_EXPLOSION(at, Find(fire ? "fun.firetype" : "fun.blasttype")->i, Find("fun.blastsize")->f, true, false, 0.4f);
    };
    auto note = [st](const char* what, bool fire, const char* how, const Vec3& at) {
        if (st->logged >= 80) return;  // the first eighty are enough to judge it from the log
        ++st->logged;
        char b[220];
        std::snprintf(b, sizeof(b), "trainer: fun %s %s via %s at %.1f %.1f %.1f (camera angles read as %s)", what, fire ? "fire" : "blast", how, at.x,
                      at.y, at.z, st->unitVotes > 0 ? "radians" : "degrees");
        Log(b);
    };

    auto bulletTick = [this, st, aimOf, pickTarget, blast, note](Ctx& c, int slot, bool fire) {
        Aim& a = st->bullets[slot];
        const std::uint32_t now = c.nowMs;
        const float range = Find("fun.range")->f;
        if (!a.armed && A::IS_PED_SHOOTING(c.ped) && now - a.last >= 180) {
            a.armed = true;
            a.at = a.last = now;
            a.from = A::GET_GAMEPLAY_CAM_COORD();
            a.dir = aimOf(c);
            a.target = Ref{};
            pickTarget(c, a.from, a.dir, range, a.target);
        }
        if (!a.armed) return;
        Vec3 at{};
        const char* how = nullptr;
        if (Valid(a.target)) {
            at = A::GET_ENTITY_COORDS(a.target, false);
            how = "target";
        } else {
            // the impact is only recorded a moment after the shot, so look for it for a quarter of a second
            for (float t = 3.0f; t <= range; t += 3.0f) {
                Vec3 p = Add(a.from, Mul(a.dir, t));
                if (A::HAS_BULLET_IMPACTED_IN_AREA(p, 2.5f, false, false)) {
                    at = p;
                    how = "impact";
                    break;
                }
            }
            if (!how && now - a.at >= 250) {
                at = Add(a.from, Mul(a.dir, range));
                how = "distance";
            }
        }
        if (!how) return;
        a.armed = false;
        blast(at, fire);
        note("bullet", fire, how, at);
    };

    auto punchTick = [st, blast, note](Ctx& c, int slot, bool fire) {
        Punch& p = st->punches[slot];
        bool act = A::IS_PED_PERFORMING_MELEE_ACTION(c.ped, 0, 0), combat = A::IS_PED_IN_MELEE_COMBAT(c.ped);
        bool starts = (act && !p.act) || (combat && !p.combat);
        p.act = act;
        p.combat = combat;
        if (!starts || c.inVehicle || c.nowMs - p.last < 350) return;
        p.last = c.nowMs;
        Vec3 me = A::GET_ENTITY_COORDS(c.ped, true);
        Vec3 at = Add(me, Mul(A::GET_ENTITY_FORWARD_VECTOR(c.ped), 1.3f));
        const char* how = "ahead";
        Ref target = A::GET_MELEE_TARGET_FOR_PED(c.ped);
        if (Valid(target) && Dist2(A::GET_ENTITY_COORDS(target, false), me) < 36.0f) {
            at = A::GET_ENTITY_COORDS(target, false);
            how = "melee target";
        } else {
            auto near = Nearby(c, SHVI_ENTITY_PED, 3.0f, true);
            if (!near.empty()) {
                at = A::GET_ENTITY_COORDS(near.front(), false);
                how = "nearest ped";
            }
        }
        blast(at, fire);
        note("punch", fire, how, at);
    };

    const std::vector<const char*> bulletNeeds = {"IS_PED_SHOOTING", "GET_GAMEPLAY_CAM_COORD", "GET_GAMEPLAY_CAM_ROT", "GET_ENTITY_HEADING",
                                                  "GET_ENTITY_COORDS", "HAS_BULLET_IMPACTED_IN_AREA", "ADD_EXPLOSION"};
    const std::vector<const char*> punchNeeds = {"IS_PED_PERFORMING_MELEE_ACTION", "IS_PED_IN_MELEE_COMBAT", "GET_MELEE_TARGET_FOR_PED",
                                                 "GET_ENTITY_COORDS", "GET_ENTITY_FORWARD_VECTOR", "ADD_EXPLOSION"};

    Toggle(C::Weapons, "fun.explobullets", "Explosive bullets", bulletNeeds, Hold::Frame, [st, bulletTick](Ctx& c, Feature& f) {
        if (!f.on) { st->bullets[0].armed = false; return; }
        bulletTick(c, 0, false);
    });
    Toggle(C::Weapons, "fun.firebullets", "Fire bullets", bulletNeeds, Hold::Frame, [st, bulletTick](Ctx& c, Feature& f) {
        if (!f.on) { st->bullets[1].armed = false; return; }
        bulletTick(c, 1, true);
    });
    Toggle(C::Weapons, "fun.explopunch", "Explosive punches", punchNeeds, Hold::Frame, [punchTick](Ctx& c, Feature& f) {
        if (f.on) punchTick(c, 0, false);
    });
    Toggle(C::Weapons, "fun.firepunch", "Fire punches", punchNeeds, Hold::Frame, [punchTick](Ctx& c, Feature& f) {
        if (f.on) punchTick(c, 1, true);
    });
    Int(C::Weapons, "fun.blasttype", "Blast type (explosive)", {}, 0, 0, 80, 1, [](Ctx&, Feature&) {});
    Int(C::Weapons, "fun.firetype", "Blast type (fire)", {}, 3, 0, 80, 1, [](Ctx&, Feature&) {});
    Float(C::Weapons, "fun.blastsize", "Blast strength", {}, 1.0f, 0.1f, 5.0f, 0.1f, [](Ctx&, Feature&) {});
    Float(C::Weapons, "fun.range", "Aim distance (m)", {}, 60.0f, 10.0f, 300.0f, 10.0f, [](Ctx&, Feature&) {});
}
