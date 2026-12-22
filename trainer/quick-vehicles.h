// Included after currentPlayer() and notice(), which are shared by the quick tools.
namespace quickVehicles {
struct Model { const char* label; uint64_t key; };
// From Kerosene's pinned vehicles.txt, keyed by the game's 64-bit model IDs.
constexpr Model models[] = {
    {"女妖 Banshee · 跑车", 0x4892be1f9e76de37ULL},
    {"Tempesta · 超跑", 0xc5dfeb180225a12aULL},
    {"Dominator · 肌肉车", 0x01a1ae9ab2380f78ULL},
    {"Sultan · 轿车", 0x17e47fd641c94862ULL},
    {"Bison · 皮卡", 0x81bdc927ee9c8d03ULL},
    {"Carbon RS · 摩托车", 0x736d06980a834213ULL}
};
constexpr int modelCount = sizeof(models) / sizeof(models[0]);
int selected = 0;
const KeroseneApiV1* api = nullptr;
const Model* pending = nullptr;
Ped requestedBy{};
Vehicle lastSpawn{};
uintptr_t serial = 0;
double elapsed = 0;
bool creating = false;

bool finitePoint(Vector3 p) { return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z); }
float distanceSquared(Vector3 a, Vector3 b) {
    const float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
    return x*x + y*y + z*z;
}
bool submerged(Vector3 surface) {
    // Shorelines report the seabed as ground. A bridge can have water below it.
    const float heights[] = {surface.z + 3.f, (surface.z > 0.f ? surface.z : 0.f) + 40.f};
    for (float height : heights) {
        alignas(16) float water[4]{};
        Vector3 probe = surface;
        probe.z = height;
        if (!WATER::GET_WATER_HEIGHT_NO_WAVES(probe, reinterpret_cast<Any>(water))) continue;
        if (!std::isfinite(water[0]) || (water[0] > surface.z + .15f && water[0] < surface.z + 80.f)) return true;
    }
    return false;
}
bool findSpace(Ped player, Vector3& spot) {
    // Keep the usual four positions first. Try both rear corners and a wider
    // ring before giving up, without relaxing the clearance or ground checks.
    constexpr Vector3 offsets[] = {
        {0,8,.5f,0}, {7,3,.5f,0}, {-7,3,.5f,0}, {0,-8,.5f,0},
        {7,-4,.5f,0}, {-7,-4,.5f,0}, {6,10,.5f,0}, {-6,10,.5f,0},
        {11,0,.5f,0}, {-11,0,.5f,0}, {6,-10,.5f,0}, {-6,-10,.5f,0}
    };
    for (Vector3 offset : offsets) {
        Vector3 p = ENTITY::GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS(player, offset);
        if (!finitePoint(p)) continue;
        alignas(16) float ground[4]{}, normal[4]{};
        Vector3 probe = p;
        probe.z += 2.f;
        auto probeGround = [&] {
            return MISC::GET_GROUND_Z_AND_NORMAL_FOR_3D_COORD(probe, reinterpret_cast<Any>(ground), reinterpret_cast<Any>(normal));
        };
        // Prefer the player's level on stacked roads. Retry with Kerosene's
        // high probe if needed, never use a point with no confirmed surface.
        if (!probeGround()) {
            probe.z = 1000.f;
            if (!probeGround()) continue;
        }
        if (!std::isfinite(ground[0]) || std::fabs(ground[0] - p.z) > 3.f) continue;
        p.z = ground[0];
        if (submerged(p)) continue;
        p.z += .8f;
        if (lastSpawn.valid() && ENTITY::DOES_ENTITY_EXIST(lastSpawn) &&
            distanceSquared(ENTITY::GET_ENTITY_COORDS(lastSpawn, FALSE), p) < 16.f) continue;
        if (MISC::IS_POSITION_OCCUPIED(p, 3.f, FALSE, TRUE, TRUE, TRUE, FALSE, player, FALSE)) continue;
        spot = p;
        return true;
    }
    return false;
}
bool samePlayer() {
    return !CAM::IS_SCREEN_FADED_OUT() && !STREAMING::IS_PLAYER_SWITCH_IN_PROGRESS() &&
        PLAYER::PLAYER_PED_ID() == requestedBy && ENTITY::DOES_ENTITY_EXIST(requestedBy) &&
        !ENTITY::IS_ENTITY_DEAD(requestedBy);
}
void clearRequest() {
    ++serial;
    pending = nullptr;
    requestedBy = {};
    elapsed = 0;
    creating = false;
}
void shutdown() {
    clearRequest();
    lastSpawn = {};
    api = nullptr;
}
void choose(void*, int32_t index) {
    if (index >= 0 && index < modelCount) selected = index;
}
// The generated names type model arguments as 32-bit Hash. Use the SDK's typed invoker
// with the full width for these three streaming calls and the entity-model readback.
constexpr uint64_t requestModel = 0x9db903cf05d701c5ULL, hasModel = 0x622a2e49ed7c4747ULL;
constexpr uint64_t releaseModel = 0xd742b065b5269106ULL, entityModel = 0x6def2c9a2589560cULL;
struct ModelLease {
    uint64_t key;
    ~ModelLease() { vh::invoke<void>(releaseModel, key); }
};
void createJob(void* arg) {
    const uintptr_t ticket = reinterpret_cast<uintptr_t>(arg);
    if (!pending || ticket != serial) return;
    if (!samePlayer()) { clearRequest(); return notice("角色已切换或正在加载，已取消生成。"); }
    const Model model = *pending;
    vh::invoke<void>(requestModel, model.key, FALSE);
    ModelLease lease{model.key};
    for (int i = 0; i < 100 && !(vh::invoke<uint64_t>(hasModel, model.key) & 0xff); ++i) {
        scriptWait(50);
        if (ticket != serial) return;
        if (!samePlayer()) { clearRequest(); return notice("角色已切换或正在加载，已取消生成。"); }
    }
    if (!(vh::invoke<uint64_t>(hasModel, model.key) & 0xff)) {
        clearRequest();
        return notice("车型加载超时，请稍后重试。");
    }
    Vector3 point;
    if (!findSpace(requestedBy, point)) {
        clearRequest();
        return notice("附近空间不足或地面不合适，请移到远离水面的开阔平地再生成。");
    }
    const float heading = ENTITY::GET_ENTITY_HEADING(requestedBy);
    if (!std::isfinite(heading)) {
        clearRequest();
        return notice("暂时无法确认角色朝向，请稍后重试。");
    }
    Vehicle car{};
    creating = true;
    const bool ok = spawnVehicle(model.key, point, heading, &car) != FALSE;
    if (ticket != serial) return;
    if (!samePlayer()) {
        clearRequest();
        return notice("生成期间角色已切换或进入加载，请先确认附近是否已有载具。");
    }
    const uint64_t actual = car.valid() && ENTITY::DOES_ENTITY_EXIST(car) && ENTITY::IS_ENTITY_A_VEHICLE(car)
        ? vh::invoke<uint64_t>(entityModel, car) : 0;
    const bool verified = ok && actual == model.key;
    char diagnostic[192];
    std::snprintf(diagnostic, sizeof(diagnostic), "Vehicle spawn: requested=%016llX actual=%016llX entity=%016llX:%016llX ok=%d",
        static_cast<unsigned long long>(model.key), static_cast<unsigned long long>(actual),
        static_cast<unsigned long long>(car.a), static_cast<unsigned long long>(car.b), static_cast<int>(ok));
    api->log(api->context, verified ? KEROSENE_LOG_INFO : KEROSENE_LOG_WARNING, diagnostic);
    clearRequest();
    if (!verified) return notice("游戏未确认生成所选车型，请查看附近后再试。");
    ENTITY::SET_ENTITY_VISIBLE(car, TRUE);
    lastSpawn = car;
    char message[144];
    std::snprintf(message, sizeof(message), "已在附近生成%s。", model.label);
    notice(message);
}
void spawn(void*) {
    if (pending) return notice("上一辆载具仍在生成，请稍候。");
    const Ped player = currentPlayer();
    if (!player.valid()) return;
    pending = &models[selected];
    requestedBy = player;
    elapsed = 0;
    ++serial;
    if (api->post_job(api->context, "生成载具", createJob, reinterpret_cast<void*>(serial)) != KEROSENE_OK) {
        clearRequest();
        notice("修改器任务队列繁忙，请稍后重试。");
    }
}
void tick(double dt) {
    // ViceHook's create call yields internally. Keep the request occupied until that
    // one call returns so a user cannot accidentally queue a second car.
    if (!pending || creating) return;
    if (!samePlayer()) { clearRequest(); return notice("角色已切换或正在加载，已取消生成。"); }
    elapsed += dt;
    if (elapsed >= 15.) { clearRequest(); notice("生成请求已超时，请稍后重试。"); }
}
bool addControls(const KeroseneApiV1* hostApi, KeroMenu page) {
    if (!hostApi->post_job) return false;
    api = hostApi;
    selected = 0;
    const char* labels[modelCount];
    for (int i = 0; i < modelCount; ++i) labels[i] = models[i].label;
    void* c = api->context;
    return api->add_list(c, page, "车型", "左右选择要生成的载具。", labels, modelCount, 0, choose, nullptr) &&
        api->add_action(c, page, "生成所选载具", "在角色附近的空位生成一辆车，保留当前座驾和座位。", spawn, nullptr);
}
} // namespace quickVehicles
