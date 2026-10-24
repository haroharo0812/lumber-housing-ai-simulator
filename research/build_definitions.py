r"""調査結果 (research/out/*.json) と手書きの定義 (research/hand/*.json) を 1 つの定義ファイルにまとめる。

    python -I research/build_definitions.py            # → src/LumberAiSim.Core/Data/definitions.json
    python -I research/build_definitions.py --check    # 書かずに検査だけ

まとめ方:
  - facts はすべてのグループの facts[] を id で合わせる (重複 id は同じ URL+anchor なら 1 つに、違えば接尾辞を付けて別物にする)
  - cases / technologies / iotDevices / regulations / stats / lessons は調査結果をそのまま (書式の正規化だけ)
  - useCases は調査結果 (usecases-arch) を基に、hand/usecases.json の patternRefs を付ける
  - components / patterns / sources は hand/ の手書き。patterns の variants は hand の部品表と、調査結果 architectures[] の
    services / buildSteps / controls / risks / iaasIntegration / iot を archId で結び付けて作る
  - 参照切れ (factRef・segment・component) は検査して落とす or エラーにする
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "research", "out")
HAND_DIR = os.path.join(ROOT, "research", "hand")
TARGET = os.path.join(ROOT, "src", "LumberAiSim.Core", "Data", "definitions.json")

SEGMENTS = [
    ("forest", "森林・原木", "植林・伐採・原木流通・スマート林業"),
    ("mill", "製材・加工", "製材・乾燥・集成材/CLT・プレカット・検品"),
    ("distribution", "建材流通・物流", "問屋・販売店・倉庫・配送・EDI・需給/価格"),
    ("sales", "住宅営業・設計", "集客・接客・提案・プラン作成・見積/積算・契約"),
    ("site", "施工・現場", "工程・品質・安全・資材搬入・施工管理"),
    ("after", "アフター・居住", "引渡し後の点検・修繕・住宅 IoT・スマートホーム・リフォーム"),
    ("corporate", "本社・共通", "経理・人事・法務・情報システム・ナレッジ・コンプライアンス"),
]
SEGMENT_IDS = {s[0] for s in SEGMENTS}
LAYERS = ["利用者", "端末・現場", "IoT・接続", "ネットワーク(IaaS連携)", "取込・連携", "データ基盤", "AI", "アプリ・体験", "統制・セキュリティ", "運用"]
LAYER_KIND = {"利用者": "user", "端末・現場": "device", "IoT・接続": "connectivity", "ネットワーク(IaaS連携)": "network", "取込・連携": "ingest", "データ基盤": "data",
              "AI": "ai", "アプリ・体験": "app", "統制・セキュリティ": "security", "運用": "monitor"}
ZONE_OF_CLOUD = {"Azure": "Azure", "AWS": "AWS", "GCP": "GCP", "SaaS": "SaaS", "オンプレ": "オンプレ", "共通": "社内"}


def load(path):
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def load_out(group):
    p = os.path.join(OUT_DIR, group + ".json")
    if not os.path.exists(p):
        print(f"  (なし) {group}")
        return {}
    d = load(p)
    print(f"  {group}: " + ", ".join(f"{k}={len(v)}" for k, v in d.items() if isinstance(v, list)))
    return d


def load_hand(name):
    p = os.path.join(HAND_DIR, name)
    return load(p) if os.path.exists(p) else {}


def s(v, default=""):
    return v.strip() if isinstance(v, str) else (default if v is None else str(v))


def lst(v):
    if v is None:
        return []
    if isinstance(v, list):
        return [s(x) for x in v if s(x)]
    return [s(v)] if s(v) else []


def num(v):
    """数値にできれば float、できなければ None (sizing の 'batch' のような文字列)。"""
    try:
        return float(v)
    except (TypeError, ValueError):
        return None


class Facts:
    def __init__(self):
        self.by_id = {}
        self.renamed = {}

    def add_all(self, group, items):
        for f in items or []:
            fid = s(f.get("id"))
            if not fid or not s(f.get("url")).startswith("https://"):
                continue
            kind = s(f.get("kind"), "html") or "html"
            rec = {"id": fid, "url": s(f.get("url")), "anchor": s(f.get("anchor")), "ja": s(f.get("ja")), "kind": kind, "date": s(f.get("date"))}
            if fid in self.by_id:
                old = self.by_id[fid]
                if old["url"] == rec["url"] and old["anchor"] == rec["anchor"]:
                    continue
                new_id = f"{fid}-{group}"
                self.renamed[(group, fid)] = new_id
                rec["id"] = new_id
                fid = new_id
            self.by_id[fid] = rec

    def ref(self, group, fid):
        if not fid:
            return None
        fid = s(fid)
        fid = self.renamed.get((group, fid), fid)
        return fid if fid in self.by_id else None


def build():
    print("調査結果を読む")
    facts = Facts()
    groups = {}
    for g in ["cases-jp", "cases-world", "tech-pricing", "regulations", "iot-devices", "usecases-arch", "stats-market"]:
        groups[g] = load_out(g)
        facts.add_all(g, groups[g].get("facts"))
    hand_sources = load_hand("sources.json")
    hand_components = load_hand("components.json")
    hand_patterns = load_hand("patterns.json")
    hand_usecases = load_hand("usecases.json")
    for name, h in [("components", hand_components), ("patterns", hand_patterns), ("usecases", hand_usecases), ("sources", hand_sources)]:
        facts.add_all("hand-" + name, h.get("facts"))
    notes = []
    dropped = []

    def fref(group, fid, where):
        r = facts.ref(group, fid)
        if fid and r is None:
            dropped.append(f"{where}: factRef {fid} が無い")
        return r

    def frefs(group, ids, where):
        return [r for r in (fref(group, x, where) for x in lst(ids)) if r]

    # ---- cases ----
    cases = []
    for g in ["cases-jp", "cases-world"]:
        for c in groups[g].get("cases", []):
            seg = s(c.get("segment"))
            if seg not in SEGMENT_IDS:
                dropped.append(f"case {c.get('id')}: segment {seg} が不正")
                continue
            cases.append({
                "id": s(c.get("id")), "company": s(c.get("company")), "country": s(c.get("country")), "segment": seg, "useCase": s(c.get("useCase")),
                "title": s(c.get("title")), "summary": s(c.get("summary")), "year": s(c.get("year")), "outcome": s(c.get("outcome")), "tech": s(c.get("tech")),
                "vendor": s(c.get("vendor")), "scale": s(c.get("scale")), "iot": bool(c.get("iot")), "cloud": s(c.get("cloud"), "不明") or "不明",
                "sourceType": s(c.get("sourceType")), "confidence": "確定" if s(c.get("confidence")) == "確定" else "推論",
                "factRef": fref(g, c.get("factRef"), f"case {c.get('id')}"), "lesson": s(c.get("lesson")),
            })

    # ---- technologies ----
    technologies = []
    for t in groups["tech-pricing"].get("technologies", []):
        prices = []
        for p in t.get("prices", []) or []:
            try:
                val = float(p.get("value"))
            except (TypeError, ValueError):
                continue
            prices.append({"item": s(p.get("item")), "value": val, "currency": s(p.get("currency"), "USD") or "USD", "unit": s(p.get("unit")), "region": s(p.get("region")),
                           "asOf": s(p.get("asOf")), "factRef": fref("tech-pricing", p.get("factRef"), f"tech {t.get('id')} price")})
        technologies.append({
            "id": s(t.get("id")), "name": s(t.get("name")), "vendor": s(t.get("vendor")), "category": s(t.get("category")), "cloud": s(t.get("cloud")),
            "tokyoRegion": s(t.get("tokyoRegion"), "不明") or "不明", "dataResidency": s(t.get("dataResidency"), "不明") or "不明", "japanese": s(t.get("japanese"), "不明") or "不明",
            "status": s(t.get("status"), "GA") or "GA", "pricingModel": s(t.get("pricingModel")), "prices": prices, "url": s(t.get("url")),
            "useCases": lst(t.get("useCases")), "notes": s(t.get("notes")), "factRefs": frefs("tech-pricing", t.get("factRefs"), f"tech {t.get('id')}"),
        })

    # ---- iot devices ----
    iot_devices = []
    for d in groups["iot-devices"].get("iotDevices", []):
        seg = s(d.get("segment"))
        if seg not in SEGMENT_IDS:
            seg = "site"
        iot_devices.append({
            "id": s(d.get("id")), "name": s(d.get("name")), "vendor": s(d.get("vendor")), "country": s(d.get("country")), "category": s(d.get("category")),
            "segment": seg, "useCases": lst(d.get("useCases")), "measures": s(d.get("measures")), "connectivity": lst(d.get("connectivity")), "power": s(d.get("power")),
            "cloudIntegration": s(d.get("cloudIntegration")), "api": s(d.get("api")), "price": s(d.get("price")), "availabilityJapan": s(d.get("availabilityJapan"), "不明") or "不明",
            "giteki": s(d.get("giteki"), "不明") or "不明", "url": s(d.get("url")), "factRef": fref("iot-devices", d.get("factRef"), f"iot {d.get('id')}"), "notes": s(d.get("notes")),
        })

    # ---- regulations ----
    regulations = []
    for r in groups["regulations"].get("regulations", []):
        dates = []
        for k in r.get("keyDates", []) or []:
            dt = s(k.get("date"))
            if re.match(r"^\d{4}(-\d{2}(-\d{2})?)?$", dt):
                dates.append({"date": dt, "event": s(k.get("event"))})
        regulations.append({
            "id": s(r.get("id")), "name": s(r.get("name")), "jurisdiction": s(r.get("jurisdiction")), "area": s(r.get("area")), "status": s(r.get("status")),
            "keyDates": dates, "summary": s(r.get("summary")), "implication": s(r.get("implication")), "appliesTo": lst(r.get("appliesTo")), "url": s(r.get("url")),
            "factRefs": frefs("regulations", r.get("factRefs"), f"reg {r.get('id')}"),
        })

    # ---- stats ----
    stats = []
    for g in ["stats-market", "tech-pricing"]:
        for st in groups[g].get("stats", []) or []:
            try:
                val = float(st.get("value")) if st.get("value") not in (None, "") else None
            except (TypeError, ValueError):
                val = None
            stats.append({
                "id": s(st.get("id")), "name": s(st.get("name")), "value": val, "unit": s(st.get("unit")), "period": s(st.get("period")), "source": s(st.get("source")),
                "trend": s(st.get("trend")), "implication": s(st.get("implication")), "factRef": fref(g, st.get("factRef"), f"stat {st.get('id')}"), "apiUrl": s(st.get("apiUrl")) or None,
            })

    # ---- lessons ----
    lessons = []
    for l in groups["usecases-arch"].get("lessons", []) or []:
        lessons.append({"id": s(l.get("id")), "company": s(l.get("company")), "year": s(l.get("year")), "what": s(l.get("what")), "why": s(l.get("why")), "lesson": s(l.get("lesson")),
                        "factRef": fref("usecases-arch", l.get("factRef"), f"lesson {l.get('id')}")})

    # ---- components (hand) ----
    components = []
    comp_ids = set()
    for c in hand_components.get("components", []):
        pr = dict(c.get("pricing", {}))
        if pr.get("factRef"):
            pr["factRef"] = fref("hand-components", pr["factRef"], f"component {c['id']}")
        comp = dict(c)
        comp["pricing"] = pr
        components.append(comp)
        comp_ids.add(c["id"])
    for c in components:
        for cloud, alt in list(c.get("alternatives", {}).items()):
            if alt not in comp_ids:
                dropped.append(f"component {c['id']}: alternatives[{cloud}]={alt} が無い")
                del c["alternatives"][cloud]

    # ---- architectures (調査) を id で引けるように ----
    archs = {s(a.get("id")): a for a in groups["usecases-arch"].get("architectures", []) or []}
    service_map = hand_patterns.get("serviceMap", {})  # サービス名 (部分一致) → 部品 id

    def map_services(name):
        """サービス名に含まれる語に当たる部品をすべて返す (順序は serviceMap の並び)。"""
        out = []
        for key, cid in service_map.items():
            if key.lower() in name.lower() and cid not in out:
                out.append(cid)
        return out

    # ---- use cases ----
    uc_patterns = hand_usecases.get("patternRefs", {})
    use_cases = []
    uc_ids = set()
    for u in groups["usecases-arch"].get("useCases", []) or []:
        seg = s(u.get("segment"))
        if seg not in SEGMENT_IDS:
            dropped.append(f"useCase {u.get('id')}: segment {seg} が不正")
            continue
        uid = s(u.get("id"))
        uc_ids.add(uid)
        use_cases.append({
            "id": uid, "name": s(u.get("name")), "useCase": s(u.get("useCase")), "segment": seg, "summary": s(u.get("summary")), "problem": s(u.get("problem")),
            "aiTech": lst(u.get("aiTech")), "dataNeeds": lst(u.get("dataNeeds")), "iot": bool(u.get("iot")), "iotDeviceCategories": lst(u.get("iotDeviceCategories")),
            "kpis": [{"name": s(k.get("name")), "typicalEffect": s(k.get("typicalEffect")), "factRef": fref("usecases-arch", k.get("factRef"), f"useCase {uid} kpi")} for k in (u.get("kpis") or [])],
            "maturity": s(u.get("maturity"), "実証段階") or "実証段階", "pitfalls": lst(u.get("pitfalls")),
            "sizing": [{"key": s(z.get("key")), "value": num(z.get("value")) or 0, "note": (s(z.get("note")) + ("" if num(z.get("value")) is not None else f" (値: {s(z.get('value'))})")).strip(), "factRef": fref("usecases-arch", z.get("factRef"), f"useCase {uid} sizing")} for z in (u.get("sizing") or []) if s(z.get("key"))],
            "patternRefs": lst(uc_patterns.get(uid)), "factRefs": frefs("usecases-arch", u.get("factRefs"), f"useCase {uid}"),
        })

    # ---- patterns (hand + arch) ----
    mixins = hand_patterns.get("mixins", {})
    phase_sets = hand_patterns.get("phases", {})
    patterns = []
    for p in hand_patterns.get("patterns", []):
        if isinstance(p.get("phases"), str):
            p = dict(p)
            p["phases"] = json.loads(json.dumps(phase_sets.get(p["phases"], [])))
        variants = []
        controls = {}
        risks = {}
        iaas = s(p.get("iaasIntegration"))
        for v in p.get("variants", []):
            # mixins (共通の部品の束) を展開してから固有の部品を足す。同じ ref は後勝ち
            expanded = []
            for m in v.get("use", []):
                if m not in mixins:
                    dropped.append(f"pattern {p['id']}/{v.get('cloud')}: mixin {m} が無い")
                    continue
                expanded.extend(json.loads(json.dumps(mixins[m])))
            expanded.extend(v.get("components", []))
            merged = {}
            for c in expanded:
                merged[c["ref"]] = c
            v = dict(v)
            v["components"] = list(merged.values())
            arch = archs.get(s(v.get("archId")))
            hops = list(v.get("hops", []))
            build_steps = list(v.get("buildSteps", []))
            fact_refs = []
            if arch:
                # services → 層ごとに 1 つの箱 (hand の hops が無いときだけ)
                if not hops:
                    by_layer = {}
                    for svc in arch.get("services", []) or []:
                        layer = s(svc.get("layer"))
                        if layer not in LAYERS:
                            continue
                        by_layer.setdefault(layer, []).append(svc)
                    n = 0
                    for layer in LAYERS:
                        if layer not in by_layer:
                            continue
                        n += 1
                        svcs = by_layer[layer]
                        refs = []
                        for svc in svcs:
                            for cid in map_services(s(svc.get("name"))):
                                if cid in comp_ids and cid not in refs:
                                    refs.append(cid)
                        names = [s(x.get("name")) for x in svcs]
                        hops.append({
                            "id": f"h{n}", "kind": LAYER_KIND[layer], "name": names[0][:40] + (f" ほか {len(names) - 1}" if len(names) > 1 else ""), "layer": layer,
                            "zone": ZONE_OF_CLOUD.get(s(v.get("cloud")), "社内") if layer not in ("利用者", "端末・現場") else ("社内" if layer == "利用者" else "現場"),
                            "protocol": s(v.get("protocols", {}).get(layer)) if isinstance(v.get("protocols"), dict) else "",
                            "detail": " / ".join(f"{s(x.get('name'))}: {s(x.get('role'))}" for x in svcs)[:600], "security": [], "componentRefs": refs,
                        })
                if not build_steps:
                    for b in arch.get("buildSteps", []) or []:
                        build_steps.append({"no": int(b.get("no") or len(build_steps) + 1), "title": s(b.get("title")), "detail": s(b.get("detail")), "console": s(b.get("console")),
                                            "cli": s(b.get("cli")), "security": s(b.get("security")), "factRef": fref("usecases-arch", b.get("factRef"), f"pattern {p['id']} step")})
                for c in arch.get("controls", []) or []:
                    title = s(c.get("title"))
                    if title and title not in controls:
                        level = s(c.get("level"))
                        controls[title] = {"id": f"c{len(controls) + 1}", "layer": s(c.get("layer")), "title": title, "detail": s(c.get("detail")),
                                           "level": level if level in ("必須", "推奨", "任意") else "推奨", "factRef": fref("usecases-arch", c.get("factRef"), f"pattern {p['id']} control")}
                for r in arch.get("risks", []) or []:
                    rk = s(r.get("risk"))
                    if rk and rk not in risks:
                        risks[rk] = {"risk": rk, "mitigation": s(r.get("mitigation"))}
                if not iaas:
                    iaas = s(arch.get("iaasIntegration"))
                fact_refs = frefs("usecases-arch", arch.get("factRefs"), f"pattern {p['id']} arch")
            # hand の hops に componentRefs が部品に無いものがあれば落とす
            for h in hops:
                h["componentRefs"] = [r for r in h.get("componentRefs", []) if r in comp_ids]
                h.setdefault("security", [])
                h.setdefault("protocol", "")
                h.setdefault("detail", "")
            comps = [c for c in v.get("components", []) if c.get("ref") in comp_ids]
            for c in v.get("components", []):
                if c.get("ref") not in comp_ids:
                    dropped.append(f"pattern {p['id']}/{v.get('cloud')}: 部品 {c.get('ref')} が無い")
            variants.append({"cloud": s(v.get("cloud")), "name": s(v.get("name")), "components": comps, "hops": hops, "buildSteps": build_steps,
                             "notes": s(v.get("notes")) + (f" (参照アーキ: {arch.get('name')})" if arch else ""), "factRefs": fact_refs})
        for c in p.get("controls", []):
            if c["title"] not in controls:
                c = dict(c)
                c["id"] = f"c{len(controls) + 1}"
                c["factRef"] = fref("hand-patterns", c.get("factRef"), f"pattern {p['id']} hand control")
                controls[c["title"]] = c
        for r in p.get("risks", []):
            risks.setdefault(r["risk"], r)
        patterns.append({
            "id": p["id"], "name": p["name"], "useCaseRefs": [u for u in p.get("useCaseRefs", []) if u in uc_ids], "summary": s(p.get("summary")), "iot": bool(p.get("iot")),
            "iotDeviceCategories": lst(p.get("iotDeviceCategories")), "iaasIntegration": iaas, "variants": variants, "assumptions": p.get("assumptions", []),
            "controls": list(controls.values()), "risks": list(risks.values()), "phases": p.get("phases", []), "kpis": lst(p.get("kpis")),
            "hoursSavedPerUserPerMonth": float(p.get("hoursSavedPerUserPerMonth") or 0), "factRefs": frefs("hand-patterns", p.get("factRefs"), f"pattern {p['id']}"),
        })
        for u in p.get("useCaseRefs", []):
            if u not in uc_ids:
                dropped.append(f"pattern {p['id']}: useCaseRef {u} が無い")
    pattern_ids = {p["id"] for p in patterns}
    for u in use_cases:
        u["patternRefs"] = [x for x in u["patternRefs"] if x in pattern_ids]

    # ---- sources (hand + 調査の deviceSources) ----
    sources = list(hand_sources.get("sources", []))
    for ds in groups["iot-devices"].get("deviceSources", []) or []:
        pass  # deviceSources は hand/sources.json に手で写す (動作確認した URL だけを使う)

    # ---- research notes ----
    for g, d in groups.items():
        for n in d.get("notes", []) or []:
            notes.append(f"[{g}] {n}")

    definition = {
        "version": 1,
        "title": "木材建材・住宅 AI 構築シミュレーター 定義",
        "capturedAt": "2026-10-24",
        "note": "2026-10-24 の事前調査 (国内外の事例・技術と価格・IoT 機器・規制・統計・参照アーキテクチャ) と手書きの部品表・パターン・情報源",
        "segments": [{"id": i, "name": n, "order": k + 1, "description": d} for k, (i, n, d) in enumerate(SEGMENTS)],
        "useCases": use_cases,
        "cases": cases,
        "technologies": technologies,
        "iotDevices": iot_devices,
        "regulations": regulations,
        "stats": stats,
        "lessons": lessons,
        "components": components,
        "patterns": patterns,
        "sources": sources,
        "facts": sorted(facts.by_id.values(), key=lambda f: f["id"]),
        "researchNotes": notes,
    }
    # 使われていない facts は残す (技術タブなどから参照されるため)。参照切れだけ報告
    print("\n落としたもの・参照切れ:")
    for x in dropped[:80]:
        print("  - " + x)
    if len(dropped) > 80:
        print(f"  … ほか {len(dropped) - 80} 件")
    print("\n件数: " + ", ".join(f"{k}={len(v)}" for k, v in definition.items() if isinstance(v, list)))
    return definition, dropped


def main(argv):
    sys.stdout.reconfigure(encoding="utf-8")
    definition, dropped = build()
    if "--check" in argv:
        return 0
    os.makedirs(os.path.dirname(TARGET), exist_ok=True)
    with open(TARGET, "w", encoding="utf-8") as f:
        json.dump(definition, f, ensure_ascii=False, indent=1)
    print(f"\n書き出し: {TARGET} ({os.path.getsize(TARGET) / 1024:.0f} KB)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
