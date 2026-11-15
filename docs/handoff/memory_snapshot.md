# 记忆文件全文（截至 2026-11-15）

来源：/Users/guoshaoyang/.claude/projects/-Users-guoshaoyang-Desktop-workdir-Ideas-Terraria-Agent/memory。这些是用户的长期偏好和项目事实，接手者必须遵守。

---
## MEMORY.md

- [Terraria runs headless by default](terraria-headless-no-foreground.md) — bulk runs on dedicated servers in parallel; foreground GUI testing later allowed; Verdent pkill + kernel symlink
- [Terraria_Agent vision and priorities](terraria-agent-vision.md) — tactic library + LLM deciding mid-run via goal-level script calls; classic first; equipment-aware; videos/
- [Don't stop to ask](feedback-no-stopping-to-ask.md) — keep going autonomously; ask only for push/merge/publish
- [Waiting on harness runs](harness-wait-loops.md) — pgrep -f self-matches; count rows; core budgets in cores (2-3 per generating server), kill by saved PIDs
- [Realistic runner-like tactics](feedback-realistic-runner-flow.md) — no harness-only structures; dirt bridges from the hellevator; replicate the whole route on fixed seeds then shorten
- [Fable = macro decisions, cheap agents develop](feedback-fable-macro-cheap-dev.md) — brief + Sonnet/Opus session for tuning loops
- [WR route order](project-wr-route-order.md) — desert bottle, house, jungle, Demolitionist, hellevator, hell bridge+box, Skeletron, dungeon loot + Mechanic + 30 Bones, WoF; no EoC
- [Reload restores everything](feedback-reload-full-restore.md) — SL must restore world+player exactly; leaked tiles are a bug
- [Save-quit ops 小退/大退](project-save-quit-ops.md) — legal route ops: clear enemies, back to spawn, honest load-time cost; not a rewind
- [From scratch + WR behavior cloning](feedback-from-scratch-bc.md) — fresh-character runs with resource plan (logged editor top-ups OK for now); copy WR Skeletron frame by frame, small reactions, then search variations
- [Sub-session cleanup](project-session-cleanup.md) — which sessions to keep/archive, move .runs first, unarchive_session to restore; archiving blocked by a hook on 2026-11-03
- [Runner notes from video](feedback-runner-video-notes.md) — pyramid from above, platform+wall prison house, no unexplained pits, dodge at speed
- [Dodge = MPC with a goal](feedback-dodge-is-mpc.md) — search motion that avoids hits and still completes the displacement
- [No focus stealing](feedback-no-focus-stealing.md) — Mac GUI clients must never go frontmost; verify before a batch
- [Hashes only from tool output](feedback-hashes-from-tool-output.md) — look up a commit hash before quoting it to another session; never guess fragments
- [Aggressive, WR-parity route](feedback-aggressive-wr-parity.md) — big iterations, paper time no slower than WR, explosives first, zero weapon grants
- [LLM decides in the run](feedback-llm-in-run.md) — no fully scripted chain; LLM picks where to go, scripts are flexible goal skills
- [MutantPilot MPC reference](reference-mutantpilot-mpc.md) — the zero-hit boss MPC repo the user pointed to; hazard field + fast motion model + beam rescue
- [Polish local execution](feedback-polish-local-execution.md) — route flow stays; extreme per-skill execution: dynamite-rain hellevator, explosive Skeletron/farming, water-crossing tricks
- [Learned policies at scale](feedback-learned-policy-big-data.md) — RL + MPC, policy/value nets guide KernelFork, many seeds or many tries; growable code
- [Upper flow, lower single goal + resources](feedback-hierarchy-goal-plus-resources.md) — goal-conditioned skills; reward = −time + wanted pickups weighted by the upper level
- [Shaft RL status](project-shaft-rl.md) — claude/shaft-rl: learn_shaft env, PPO, MPC shield built; 0 rides to hell yet; traps that cost runs
- [General code, small LLM lubrication, scale by compute](feedback-general-code-scale-compute.md) — skills grow themselves; oracle ceiling before training; since 2026-11-15 light prototypes and cluster experiments may run without asking
- [Jungle pilot first](project-jungle-pilot.md) — jungle loot leg is the first pilot; three-arm tour numbers; v0 loop results and what is not shown; tiny worlds; round 2 running
- [Neural chooser, goal tags, wiki graph](feedback-neural-chooser-tags-wiki.md) — net ranks searched candidate futures; goals as tags with experts and reminders; recipe/wiki paths; known map first

---
## feedback-aggressive-wr-parity.md

Said 2026-11-04: "进行激进的迭代，然后流程要理论不弱于世界纪录。要用雷管手雷之类的非常规激进方案。武器都要手动获得。"

**Why:** ledger rounds mostly saved time while Wall kills sat near 5–10%. Polishing a slower route with bow fights and granted throwables can't reach the WR.

**How to apply:**
- Big structural changes per round, not small A/Bs. A temporary drop in kill rate is acceptable while switching plans.
- Keep a per-stage time budget against the WR. A stage whose design is slower on paper gets redesigned, not tuned.
- Explosives are the main tools: hellevator, Skeletron, Wall, trouble on the road.
- Weapons, explosives and ammo come from loot, purchase or crafting in the run. Zero editor grants for them. This tightens [[feedback-from-scratch-bc]]; non-weapon grants remain logged and shrinking.
- Reverses the parked dynamite leg and bow Skeletron in [[project-wr-route-order]].

Added same day: "可以先筛种子，并且提升运气值（系统可以提升）再固定的好种子里面来迭代。" Screen seeds first, raise the luck value through the system (harness side), then iterate on a fixed set of good seeds. Log the luck setting in every result so lucky and normal runs stay comparable.

Added 2026-11-05: "我们可以调幸运值和筛选地图先保证钱不太缺，后面再通过优化参数来省钱或者赚更多的钱。先把链路跑通。" Priority is a complete explosive run first, even slow. Money comes from seed choice for now; saving or earning more is later tuning, so the money stage's WR-parity redesign is deferred. Luck is already at the game's cap and hardly moves money.

---
## feedback-dodge-is-mpc.md

Said 2026-11-04: "躲避的原理就是mpc搜索如何不被打到并且完成目标的位移".

**Why:** the road evade scored only damage, penalized moving and froze the task, so the pilot took hits with no answer.

**How to apply:** dodging means one receding-horizon cost: hits + hazards + lost progress toward the goal, with threats that react to the rollout's position. See [[feedback-runner-video-notes]].

Added same day: attacks belong in the MPC too, so every shot fired hits. The search should look much further ahead, compressing equivalent states. RoadMpc v1 (14 policies, 45 ticks) was judged clearly not ideal, and its dodging still wrong.

---
## feedback-fable-macro-cheap-dev.md

The main-line session runs on Fable, which is expensive. Said 2026-11-01: "你作为主线只负责宏观决策…下面开发的agent要考虑一定的经济性".

**Why:** tuning loops (edit, build, run 5 seeds, read logs, repeat) burn many tokens on mechanical work; the design and the go/no-go decisions are the only part that needs the big model.

**How to apply:** write the design as a brief (mechanism, exact rules, test command, pass criteria) and start a `fresh` session in this worktree; review its results and decide the next step here. Model/effort (said 2026-11-01): most dev sessions and subagents on Opus at effort `medium` (xhigh/max wastes tokens); Sonnet for tuning loops; Haiku for trivial mechanical pieces. Set `effort` explicitly on every start_session / Agent call. See [[feedback-no-stopping-to-ask]], [[feedback-realistic-runner-flow]].

---
## feedback-from-scratch-bc.md

Said 2026-11-03: "我觉得一定要从头开始，要规划物资，缺物资可以用编辑器加，后面慢慢设法少用。skeleton那里世界纪录是非常非常简单的一个流程化的操作…要逐帧地学习它的逻辑。主要是一个behavior cloning的过程，有小幅的反应的成分。你也可以用搜索算法来进行路径变分来做优化。"

**Why:** stitching runs together from checkpoints hides how far the route really is from working end to end. Inventing our own tactics for Skeletron wasted 11+ variants, while the WR uses a simple scripted procedure that can be copied.

**How to apply:**
- Benches and claims are judged from a fresh character, with a resource plan for the whole route.
- A shortfall may be filled with an editor grant. Each grant is logged per item and amount, reported separately from the cheat audit, and the goal is to drive grants down over time.
- For WR segments (Skeletron first, later the WoF and others), extract the runner's procedure frame by frame from the reference video, at 1080p: `videos/reference/classic_ml_sn0wmak3r_4812/video_1080.mp4`. Replay it as a script with small reactive corrections, then search over path, timing and aim variations around it.
- Don't design new tactics from scratch when the WR has one.

See [[project-wr-route-order]], [[feedback-realistic-runner-flow]].

Added 2026-11-05: Skeletron is close to a memorised script. User: study several WR runs frame by frame; "本质上是挖掘2个坑把雷管塞进去，炸骷髅王造成巨量伤害". Arrow damage with an explosive last hit doesn't count as the explosive method.

---
## feedback-general-code-scale-compute.md

User, 2026-11-14: "我对你的进度稍微有些失望…我们来brainstorm一下如何参数学习和代码hybrid…这个策略可以有记忆，可以路由到不同专家。可以调用各种很强的插件，大模型可以帮忙写一些插件不过我觉得最好还是模型自己选择出来一些插件"; "你开发的很多插件不够好，我希望这些插件也可以自己学习，自己生长…如何建房子最快，这个或许需要搜索…很多策略或许很久之后会产生影响"; "我们先不做大规模高成本的开发，主要还是讨论，如何把代码做到尽可能普适（允许LLM来进行少量的润滑），然后利用算力scale".

**Why:** four days of shaft RL on 17 hand-written options ended at pickaxe speed (an oracle over the options showed the action space itself could not reach the target); hand-written stage-specific skills were the weak part.

**How to apply:** while this holds, do design discussion, not big builds or large cluster runs; propose only cheap proofs (hours, tens of processes, ~100 lines) and wait for a go-ahead. Designs should keep stage-specific code to a goal predicate + prices, keep primitives always available, let skills be discovered by search and admitted by measurement, treat delayed cross-stage effects explicitly (the route as judge), and show a compute-vs-performance curve. Measure the action space's ceiling (oracle) before training anything. See [[feedback-learned-policy-big-data]], [[feedback-hierarchy-goal-plus-resources]], [[project-shaft-rl]].

Update 2026-11-15: the user lifted the discussion-only limit for light work: "尽可能利用集群的资源，做一些轻量的实验，把prototype做出来，或许可以生成超小世界来让闭环更容易实现？". So light prototypes and cluster experiments (within the half-cores rule) may run without asking; big rewrites still need a go-ahead. Prototype files on claude/shaft-rl: mod/BossPilot/Learn/GoalEnv.cs, CostToGo.cs, learn/goal_loop.py, BOSSPILOT_WORLD_SIZE for tiny worlds (see [[project-jungle-pilot]], [[feedback-neural-chooser-tags-wiki]]).

---
## feedback-hashes-from-tool-output.md

Only quote a commit hash (or a hash fragment like "65a…") that an earlier tool call in this turn printed: run `git log --oneline -1` first, in its own call, then write the message. Never send the message in the same batch as the commit that creates the hash.

**Why:** in the campaign-eoc session (2026-11-03/04) invented hashes went to the parent and survival sessions six times, each needing a correction message; peers cherry-pick by these hashes.

**How to apply:** before any SendMessage naming a commit, check the hash appears verbatim in tool output above. If not, look it up first. Related: [[feedback-no-stopping-to-ask]].

---
## feedback-hierarchy-goal-plus-resources.md

User, 2026-11-10: "我觉得上层要给流程，然后下层再变成单一目标，但是还要顺便收集一些资源。"

**Why:** a skill that only chases its goal wastes the chance to grab ore, gems, crystals or chests it passes; a skill that plans its own detours fights the route. The route (or the LLM director) knows what is short.

**How to apply:** learned skills are goal-conditioned. The upper level passes the single target (e.g. reach the hell row) plus a resource-want vector (coins, ore, gems, Life Crystals, chest value, sticks); the reward is minus time plus the wanted pickups weighted by that vector, so detours are traded against time by the policy itself. Same for scripted skills. See [[feedback-learned-policy-big-data]], [[feedback-llm-in-run]], [[project-wr-route-order]] (the shaft may bend for side resources).

---
## feedback-learned-policy-big-data.md

User, 2026-11-09: "可以考虑一下开发一种可生长的代码，甚至直接做强化学习…强化学习模型配合代码，带有mpc的类型…动用大数据的力量，用大量的种子或者单种子大量的尝试来优化出一个非常强大的policy，我喜欢这种policy".

**Why:** hand-built skills kept stalling round after round (the shaft search failed 3 benches in a row, the pickaxe winning because the score was myopic); the user wants compute and data, not hand-tuning, to make execution strong.

**How to apply:** frame skill work as learned policy + value nets guiding KernelFork MPC (AlphaZero-style expert iteration, MPC as a safety shield), trained on many seeds and on fixed seeds with many tries; LLM-written skill code evolved by bench fitness is the "growable code" half. Skill structure stays code, fine control is learned. Sim fidelity (no tile leaks, exact restore) comes first or the learner exploits bugs. See [[feedback-dodge-is-mpc]], [[reference-mutantpilot-mpc]], [[feedback-polish-local-execution]], [[feedback-llm-in-run]].

---
## feedback-llm-in-run.md

Said 2026-11-08, after learning `chain_c` runs with no model call: "我觉得这个非常错误，我们的跑图需要LLM来标定去哪里，而不是脚本机械决策。脚本要足够灵活。…我觉得LLM要更多参与决策"

**Why:** a fixed step list can't react to the world the way a runner does: which tree, which chest, when to give up a target, what to do when money or sticks run short.

**How to apply:**
- The LLM picks targets and order at goal boundaries and on triggers. Scripts execute flexibly and report back with structured results.
- Scripts are skills with parameters and stop conditions, not a fixed route.
- Compare against the rule order on the same bench.
- `scripts/director.py` (Codex decider, game paused at boundaries) is the existing base. Before 2026-11-08 it was used only on the hardmode Destroyer leg.

Reaffirms [[terraria-agent-vision]].

---
## feedback-neural-chooser-tags-wiki.md

User, 2026-11-15 (design discussion, replying to my jungle-pilot answer):
- On expected chest value / map memory / price table: "这里就可以作为一些上下文给到模型，作为参考即可" (context for the model, reference only, not hard rules).
- "可以先定义几个小的任务（比如说探索丛林，到达地狱，拿到某些材料），这些任务如何合并成整个流程…一个是做一些router到experts，但是也有主expert。不过这些功能假如结合代码确实会比较难以融合。或许神经策略控制代码确实是一个好方法，比如说可以把未来的行为，搜索出来的几个轨迹prefill给神经策略来做偏好选择。"
- "拿到材料或者达成下一个目标或许可以做成标签和对应的专家，然后注入到模型里面，未完成的时候就一直有提醒。其实人类速通的时候也都是条件反射，有明确的目标意识…时刻留意。"
- "我们还需要把wiki整合进来，需要知道物品的各种合成路径，这种很难依靠试错，因为很多刷取合成转化路径太长了".
- Chose "先用已知地图" for the jungle pilot (fog of war postponed).

**Why:** separate code experts with hard hand-offs are hard to fuse; long craft/farm chains cannot be found by trial and error.

**How to apply:** design around one interface: code (scripts, experts, search) only proposes short futures, the exact engine previews them, the net ranks them under goal tags (my reading of the user's idea; the user has not confirmed details). Open goals/wanted items are tags in the context every decision, each with a proposer. The acquisition graph should come from the game's own tables first (CraftPlan already plans over Main.recipe; shops, drops, sources are still hand-written in the 94-step route file), wiki only for what tables lack; a wiki download needs permission. See [[project-jungle-pilot]], [[feedback-general-code-scale-compute]], [[feedback-llm-in-run]].

---
## feedback-no-focus-stealing.md

Said 2026-11-04: frequent foreground Terraria processes taking focus disturb their work.

**Why:** filming launched a new client per clip, so focus jumped about every minute.

**How to apply:** before any Mac GUI client batch, check that the frontmost app never becomes Terraria or dotnet. Prefer few long-lived clients. See [[terraria-headless-no-foreground]].

---
## feedback-no-stopping-to-ask.md

User said "别停下来问问题" (2026-10-29), then "别停下来问问题，持续执行数天" — keep executing for days without stopping to ask.

**Why:** they don't micromanage (see [[terraria-agent-vision]]) and review results occasionally; a question or a "which next?" wrap-up stalls the run until they return.

**How to apply:** after finishing a capability, pick the next item from the roadmap yourself (Master weak spots, cart dodging, nurse, tactic router, Classic full run, videos) and keep going; record results in docs/KB and commit locally. Don't end a wrap-up with a blocking choice. Still never push, merge into main, or publish without explicit authorization.

---
## feedback-polish-local-execution.md

Said 2026-11-08: "流畅还是写在skill里面不用改，更多是中层的决策。还有底层执行的优化。比如说地狱直通车，肯定需要雨落+雷管会快非常多。然后打骷髅王，用弓肯定太慢了。刷怪也是。还有跑图要开发出超级快的黑科技，过水域不用老老实实搭建过去。我们要把局部雕琢到极致，不然不可能打出流畅的流程"

**Why:** a fluent run is only possible once each local piece is near-optimal; route order isn't the bottleneck.

**How to apply:**
- Don't rework the route's skill flow.
- Spend effort on mid-level decisions ([[feedback-llm-in-run]]) and on per-skill execution, searched on the real kernel (KernelFork).
- Targets:
  - Hellevator: Dynamite falling with the pilot ("雨落", my reading: the user didn't define it).
  - Skeletron and mob farming: explosives, not the bow.
  - Traversal tricks found by search, not careful bridging over water.

Each piece gets a fixed bench state and a time metric against the WR.

---
## feedback-realistic-runner-flow.md

Build tactics the way a runner does them, not with harness-only structures. Said 2026-10-31
after seeing the WoF kill on a Hellstone deck + roof: "一般用地狱直通车的泥土来搭建…经典速通只要很短的平台，
有脚本的精算能力可以自进化刷到尽可能短". Also: first replicate the entire Classic route end-to-end on a
few concrete seeds (3, 7, 11…) as realistically as possible, then optimize segment by segment;
a new seed that breaks something means a new tool, not a special case.

**Why:** the goal is a real speedrun by script, so anything the harness places that a player
could not (unbreakable decks, kilometre runways, pulled-in bosses beyond what a doll throw gives)
is a result that does not transfer to the campaign. Scripts beat humans at if/else and planning
(MPC / heuristic search over the kernel's own rules: StickSim, the wall's height scan), humans
beat scripts at perception, so the perception side gets dedicated scripts plus the LLM pausing
the game to decide.

**How to apply:** materials come from the run (dirt from the hellevator, ~500-2000 blocks);
bridges are short dirt rows at the row the boss's own rule puts its mouth; parameters like bridge
length are swept to the minimum that still wins. The campaign session (claude/campaign-eoc) owns
the end-to-end replication; the main-line session delivers tactics into it. See
[[terraria-agent-vision]], [[terraria-headless-no-foreground]].

User, 2026-11-02 ("我们的脚本必须很灵活"): prefer optimization over fixed rules. Example: the WoF runway's shape (steps, jumps, holes) is chosen by the planner, which maximizes hits on the boss under the kinematic constraints. Dynamite release points, angles and timing are precomputed, not hand-tuned.

User, 2026-11-02: every script must run under an always-on guard while traveling or working. It kills or escapes monsters and never falls off cliffs or into lava. The guard is one shared layer, not a per-step rule. Also: an NPC teleports home or respawns only when the player is far away, so never wait right next to the house for the Guide.

---
## feedback-reload-full-restore.md

Said 2026-11-02: "读档肯定要求完全还原世界状态呀，保留方块是恶性bug". I had planned the WoF row's reload budget on the idea that laid row cells persist across reloads. That was wrong.

**Why:** save/load is allowed only as an honest SL. Any tiles, liquids, items or inventory carried past a reload would be a cheat that a real runner can't do.

**How to apply:** a reload restores the .wld and the .plr from the same checkpoint. The only progress that survives is what a real checkpoint saved. The cheat audit should flag any mismatch after a reload. Never design a step around progress surviving a reload. See [[project-wr-route-order]], [[feedback-realistic-runner-flow]].

Confirmed by the user 2026-11-02 ("Yes, exact"): a reload also restores the pilot's exact position, velocity, life, buffs and spawn point, like a snapshot, instead of the real save-and-quit start at world spawn. This removes the 500–1500 tile walk back through the crimson that caused most k_bones deaths.

---
## feedback-runner-video-notes.md

Said 2026-11-04 after watching debug_s308.mp4:

- Pyramid: dig from directly above the entrance. Runners use the NPC housing query to spot an oversized room under the desert, get the outline, then dig down with the fewest blocks. Don't dig through the sandstone body.
- House: platforms plus walls, the "prison" build. Ours is slow and costs too much material.
- Pit then climb back (j_stone) looked pointless; every detour should have a visible reason.
- On the road the pilot has no answer to monsters. It should keep its speed and dodge by moving.

**Why:** the user judges by how a real runner plays, and video shows things that step stats hide.

**How to apply:** review route behavior against runner habits, not only funnel numbers. Moving evasion is not the same as removing the combat stop: hell_no_preempt removed the stop with no dodge and made hits worse. See [[feedback-realistic-runner-flow]], [[feedback-from-scratch-bc]].

More notes, same day: arrows should almost never miss (misses mean a script bug); no circling underground without a visible purpose (hl_ore); no walking out of the dungeon after Skeletron (k_loot); the Guide's hell house can be a tiny isolated box high up, not on the runway.

Added 2026-11-08: "在地面上建房子很低效，房子的房间用木头也很低效，其实门可以用平台来取代。开局的房子标准方法是借助树建在天上。" Opening house goes up in the air, anchored on a tree, not on the ground; platforms replace doors; minimise wood. Matches the WR surface house study (floating on stilts, platform ceilings, no doors).
Also 2026-11-08: screen for tall trees near spawn; shake trees in passing and eat dropped fruit (Well Fed adds move speed); pick sunflowers and plant one when the speed buff is missing; the pilot may be dying to its own Dynamite at the Wall.

---
## harness-wait-loops.md

Don't wait on a harness run with `pgrep -f "<run name>"`. The waiting shell's own command line contains the run name, so it matches itself and the loop never ends. macOS `pgrep` also treats `\|` as a literal, so `"a\|b"` matches nothing and the loop exits at once.

**Why:** both happened on 2026-10-30; two wait loops hung past their timeout and one returned before the run finished.

**How to apply:** count result rows (`cat .runs/<run>/w*/out/results.jsonl | wc -l` against scenarios × attempts), or run the trial itself as the background command and wait for its completion notice. Related: [[terraria-headless-no-foreground]].

Core budgets are in cores, not processes (measured 2026-11-15): a server generating a world uses 2-3 cores, a campaign server about 1.5, a learn server about 1.1; 150 learn servers on a 384-core node halved per-process speed, so use at most 96 for speed numbers. Agents broke the 190-core limit three times by counting processes; brief them to measure pcpu right after launch and to start pools in steps. A pkill -f pattern also killed the launching ssh shell: kill by saved PIDs.

---
## project-jungle-pilot.md

User, 2026-11-14: "如何做分层的rl之类的，全局传奖励可能有些太慢了。然后物资的收集和整理，可能是一个很dirty的事情。我们可以先试一下跑通丛林探索，拿到尽可能多的饰品生命水晶和钱。然后顺便或许就把躲避攻击之类的插件迭代好了。policy如何迭代，如何融合真实引擎搜索。"

So the pilot stage moves from the dynamite shaft to the jungle loot leg (route steps g_gate / j_chests / g_topup; code in Campaign/WrShopping.cs ChestCrawl + JungleAccessoriesTask, Explore/Navigator.cs, Guard.cs, Combat.cs, scripts/price_tour.py; numbers in docs/route_budget.md).

Baseline to beat (campaign's hand-written tour, no boots, Copper Pickaxe): 90 worlds median 10.8 gold in 400 s and 14.9 in 520 s; bench seeds 12-24 gold in 400 s; WR has 18-32 gold by ~380 s; the "mining is 43-56% of tour time" figure was unsourced (measured later: 25%).

**Why:** dense, additive, measurable reward (unlike the shaft's sparse lethal task); many worlds are cheap; enemies make dodge a real, shared skill; the user finds whole-run reward propagation too slow.

**How to apply:** each level gets a local signal in seconds (skill: time to subgoal + priced pickups; adjacent stages: chained stage value / measured prices; whole run: only a few prices and route choices by full rollouts). Measure ceilings (tour order, leg execution, information) before training. Still under [[feedback-general-code-scale-compute]]: design and cheap proofs first. Decided 2026-11-15: the user chose the known map first (fog of war postponed). See [[project-shaft-rl]], [[feedback-dodge-is-mpc]], [[feedback-hierarchy-goal-plus-resources]].

Measured 2026-11-15 (three-arm tour, 20 starts, 5 seeds; rows in the session scratchpad tour3/ and on pro5kvrdma5 lane shaftrl .runs/tour3_*): per run normal spawns / invulnerable / no spawns = 4.50 / 5.25 / 7.55 chests reached, 1.28 / 1.72 / 2.67 gold per minute. Enemies being present halves the gold rate; invulnerability alone returns little (rejected stops from the danger-priced plan cost, fight/evade time 12-15%, stalls 10-15%). Digging is 25% of stop time with no spawns (not 43-56%), placing blocks 28%, moving 44%. So the gain is in not stopping for enemies ("dodge at speed"), not in avoiding damage. Findings sent to the campaign session the same day.

Prototype v0 (claude/shaft-rl commit fc8e3d3, step learn_goal: code proposes futures, engine previews, chooser picks): teacher N=16 minus base +10.7 s on 4 training worlds, +38.1 s on held-out 1836, deaths 60 -> 9 of 200 (60 s micro episodes). Not shown yet: a net adding anything (student copied the hand score; reflex no better than base), an exact fork over an episode (same start replayed in one process differs on half the starts), comparison with the scripted tour. Tiny worlds: BOSSPILOT_WORLD_SIZE=WxH, generator floor 2050x780, 64 worlds at 2100x800 on pro5kvrdma5 lane tinyworld; Take 1.9x faster, rollouts 1.36x. Round 2 (workflow wf_15ad9950-201) addresses these; clean test set = tiny seeds 49-64.

Design-panel facts to remember (2026-11-15, read from code, not run): KernelFork's snapshot has no chest contents and does not restore BossPilot.Explore statics (no chest opening or Navigator inside rollouts until fixed); Kinematics.MoveStats.Cloud reads CloudInABottle only, so the Navigator plans no double jump with the Sandstorm in a Bottle; the "mining 43-56%" figure has no computation in the tree (three-arm tour run measures it).

---
## project-save-quit-ops.md

Registered by the user 2026-11-02: "还有一个操作叫做小退和大退，可以用于消除附近的怪物和回到出生点".

- **小退 (save and exit to the menu, then re-enter the world):** the world and player are saved as they are now. On re-entry hostile enemies are gone and the player stands at their spawn point (bed if set, else world spawn). It does not rewind anything. Our checkpoint reload, by contrast, rewinds to an older save and restores the exact position ([[feedback-reload-full-restore]]).
- **大退 (close the game, restart, re-enter):** the same effect plus a longer load. Any process-level state that 小退 keeps but a restart clears is what would separate them. Check the kernel for it.

**Why:** a real runner uses these as a free teleport home and an escape from danger. The route and the LLM director should be able to choose them instead of walking, recalling or dying.

**How to apply:** an operation the route and director can pick (a retreat with no recall item, escaping a pack, getting home after a chest crawl), charged on the clock at the measured load time. It must be a real save, not a harness shortcut ([[feedback-realistic-runner-flow]]). See [[project-wr-route-order]].

---
## project-session-cleanup.md

The user asked on 2026-11-03 to archive the sub-sessions that are no longer needed, and to know how to restore them.

**Keep:**
- campaign (local_2456cf45…)
- survival (local_59a4ae06…)
- wr-video-research (local_e318e4f6…)
- master-boss (local_352a7038…). It has an uncommitted SkeletronPrime.cs change, so it must not be archived without a commit first.

**Safe to archive:** all of these had clean worktrees on 2026-11-03.

| Session | ID | Branch |
|---|---|---|
| wr-jungle-dyn | local_5ca123eb | claude/wr-jungle-dyn-8d8989 @6c4a542, merge-ready for the campaign |
| wr-hell-bones | local_6fe10315 | @25bacb0 |
| wr-desert | local_18c32e5f | @67cd3ef |
| tune-weak-boss | local_feac6be8 | claude/beautiful-pike-34aa31 @17177fc |
| exploration-combat | local_798e32e7 | claude/epic-cray-07ddae @4f51283 |
| hv-schedule | local_599f4ca4 | main checkout |
| fix-explore-stalls | local_ebe7f174 | main checkout |
| record-video | local_6519c0a5 | main checkout |
| fix-three-scenarios | local_170ff7bb | main checkout |

**Run data first:** archiving deletes a worktree, and the gitignored `.runs/` goes with it: jungle-dyn 17G, hell-bones 2.3G, others under 0.5G. Before archiving, move each worktree's `.runs` into the main checkout's ignored `.runs/_archived/<worktree>/`. Branches survive archiving.

**Restore:** `list_sessions include_archived:true`, then `unarchive_session <id>`. The worktree is re-acquired on the session's next turn. Move the run data back from `.runs/_archived/<worktree>`.

**Status 2026-11-03:** all 9 archived after the user left auto mode. Run data is in `.runs/_archived/<worktree>/` in the main checkout; branches kept.

---
## project-shaft-rl.md

Main session built the hellevator learning stack on branch claude/shaft-rl (worktree .claude/worktrees/shaft-rl, lane shaftrl on pro5kvrdma3, trainer env /data/env/a3b/bin/python CPU-only):
- `mod/BossPilot/Learn/ShaftEnv.cs` step `learn_shaft`: each episode is one KernelFork rollout from the step's start state (reset = Restore), TCP to `learn/shaft_ppo.py`; options mode (17 written skills) or primitive mode; Go-Explore archive per 50-row band; MPC shield (trainer's top-3 + expert + random rolled on the kernel, nested Run; value-guided pick among safe ones, distilled into the policy); daytime training starts.
- KernelFork.Run made re-entrant on that branch (campaign owns KernelFork.cs; tell it at merge).
- Determinism verified (same traj hash), leaks 0; whole-world Take 34 ms after warm-up (first one ~250 ms), restore 18 ms.

Status 2026-11-13 (shM6/shN6 trained ~48 h, 3,266 updates each, masks + stall-as-failure + gated wait): training surface median 250-360 rows in 240 s, mid-shaft (archive) starts reach hell 8-10%. Greedy eval on 10 states x2 (900 s, 60 s stall): 0/20 to hell both; shN6 median 259 rows (best 684), shM6 97.5; ends mostly stalled; seed 1836 (held out) 40-149 rows. Oracle beam search over the 17 options (beam 12) found 71-87 rows/~75 s on 8 states (pick-only) and 206-215 rows only on 1266 caves: the option set lacks a safe fast dynamite descent.
Earlier status 2026-11-10 13:10: best runs (shM2/shM4) median ~100-190 rows in 240 s, deepest ~500-640, 0 rides to hell; pick-level speed. Not done.

Traps found (each cost a run): death penalty too large -> "never throw"; options reading only candidate 1 (2nd/3rd zeroed to pick_down) biased every shield/MPC run; 1-tick options (fight/wall with nothing to do) became free stalls; pickaxe aimed only at solid tiles stalled on pots/chest tops; platforms need an adjacent wall, a blasted crater is ~15 wide; nightly zombies dominate deaths at the bench states (WR digs by day).

**Why:** the user asked for RL + MPC at scale ([[feedback-learned-policy-big-data]]) and a goal-conditioned lower level ([[feedback-hierarchy-goal-plus-resources]]).
**How to apply:** read ShaftEnv traces (BOSSPILOT_LEARN_TRACE=1) before tuning; check option durations and candidate plumbing first; the carpet mechanics (budget, reset) are still unmeasured and are the WR's brake.

---
## project-wr-route-order.md

Fixed by the user 2026-11-01: the main line follows the Classic WR opening, nothing extra. Order: desert Sandstorm in a Bottle (seeds without one are rejected by a prefilter, i.e. reroll) → home NPC house → jungle chest crawl for accessories → Demolitionist arrives, buy dynamite → dynamite hellevator → house in hell that allows round trips (housing-invalidation mechanic) → Skeletron at the dungeon door at night, then 30 Bones → Wall of Flesh → onward per Sn0wMak3r 48:12 (`docs/kb/routes.md` on work/speedrun-kb). No Eye of Cthulhu. Save/load allowed (user, 2026-11-01): death reloads the latest checkpoint, lost time counted. Dynamite-buying leg skipped for now (user, 2026-11-01): money crawl cost 500-3500 s for 0-34 sticks, and under ~100 sticks the hellevator saves almost nothing; route flag `dynamite_leg` false, revisit when money is plentiful. Tested 2026-11-01 (jungle-dyn round 5, 633c69f): selling jungle loot gave 14-87 sticks and lost 1500-3200 s per run; even an ideal campsite + cavern-chest tour loses 150-590 s, because 100 sticks save only ~135 s. Leg stays off; WoF may still need a small stick buy. Earlier user hint: the money comes from selling the jungle crawl's many small pickups to the Merchant / Arms Dealer ("there's technique to it"), not from coins found.

**Why:** the goal is the speedrun itself; side bosses and farming loops waste effort.

**How to apply:** the campaign session (claude/campaign-eoc) owns the route file and integrates; look-ahead sessions build one segment each on branches cut from claude/campaign-eoc (2026-11-01: wr-desert, wr-jungle-dyn, wr-hell-bones). The user wants a time estimate with plans. See [[feedback-realistic-runner-flow]], [[feedback-fable-macro-cheap-dev]].

User, 2026-11-02: Skeletron in Classic should be killed with dynamite (the current WR's main method: hard but fast) plus grenades. Master runs use the Nurse plus a minecart, which Classic can't afford. WR routes differ subtly, so study many runs (10–100), subtitles included, cheaply on Haiku. The research session wr-video-research writes to docs/kb/wr_runs/.

User, 2026-11-02: the WoF runway need not be flat. It may be stepped and have a few small holes, as long as dynamite can't fall through. Solid blocks can't be placed into lava cells (kernel: Player.PlaceThing_Tiles_CheckLavaBlocking); water and honey are fine.

User, 2026-11-02: the WoF summon in speedruns is to move the Guide into a hell-house room and kill him with lava, by pouring it on him or dropping him into it. Runners don't hunt the Voodoo Demon for the doll.

WR frames (2026-11-02, docs/kb/wr_runs/analysis.md §8 on claude/wr-video-research-b5af36): Sn0wMak3r 46:32 (v1.4.5.8) is the new WR.
- Skeletron: 320 max life, dynamite only, about 14 sticks in 16 s from the grass slope outside the dungeon entrance at night, no hook.
- Dynamite: benshapiro had about 146 sticks at 7:20, most spent on the hellevator, funded by selling loot to the Demolitionist.
- WoF: 17 sticks and about a 43-block dirt bridge; Sn0wMak3r kills it in about 25 s.
- Save-and-quit (小退) once, right after the WoF, to get home.
- World rerolling is allowed (the user confirmed the speedrun.com rules, 2026-11-02): world selection is a core part of the route, and the prefilter picks rich worlds (bottle, pyramid gold, crystals).
- Dynamite is 20 silver, a grenade 75 copper. benshapiro's 146 sticks: about 90 on the hellevator, 24 on Skeletron, 17 on the WoF, funded by a rich pyramid (about 30 gold) plus jungle loot.
- Life Crystals are eaten in one batch before Skeletron: 4 to 11 per seed.
- Our 4 test seeds are poor worlds, with at most 4.4 gold in the pyramid. The prefilter is being extended to score money and crystals.
- World selection may use full map knowledge, since a reset restarts the timer and costs no run time. During the run, the pilot acts only on what a runner could know: chest value by expected loot, and crystals only once plausibly seen.
- Money gap solved (2026-11-02, jungle-dyn round 10, 1733b78): the desert around a top pyramid holds 18–32 gold across all its chests and pots plus sales, which matches the WR's ~30 gold. Our route opened only the bottle chest and kept too much. 1.4.5.8 world generation and prices match our 1.4.4.9 kernel. Next: a time-boxed desert loot tour and a wider sell list.
- Skeletron dynamite is parked (2c62e7b, harness only). The route keeps the bow + loop guard + crystals. The engine stick predictor (StickSim.Engine, 066034e) is reusable for the WoF.
- Milestone 2026-11-02: first WoF kill through the route (seed 47, run wk_s47_1, commit f1b3e2a on claude/campaign-eoc). Staged chain from x_wood, the Guide killed with bucket lava, a 31.5 s fight with 25 sticks + Lead Bow on a flat row, cheat audit 0. Game clock at the kill 24092 s (WR about 16 min); 28 deaths undone by reloads. Open: the seed 47 Skeletron kit regression (bars spent on the hell house).

**WR hell leg (2026-11-03, from docs/kb/wr_runs/hell_house/reference.md on claude/wr-video-research-b5af36):**
- The "hell house" is a spawn box only: a dirt ring about 6×5 with a bed, torch, workbench and door. It takes about 14 s.
- He is in hell for about 82 s, from landing to Recall Potion. He bridges about 120 tiles with dirt, crafts nothing in hell, and builds no cover.
- His kit is 120 life, no armor, no bow, and throwables only: grenades, bombs, throwing knives.
- Decision: no Molten Fury or Obsidian Skin. Clone this procedure instead (`hl_spawnbox`).
- **Correction:** the spawn box is NPC-valid housing, and the Guide moves in on his own.

**WR WoF leg** (docs/kb/wr_runs/wof/reference.md, add8017):
- **Return:** 小退 from the dungeon puts him back at the box spawn. He Recalls to the surface to shop, then Recalls back into the box.
- **Summon:** a lava bucket poured onto the Guide in the box.
- **Arena:** a dirt row of 34 blocks laid in 5.5 s on a platform about 12 tiles below the box, right before the summon.
- **Fight:** dynamite, a 29 s kill, no damage taken, at 180 life.
- **WoF fight correction** (wof/fight_kinematics.md, 40096cd):
  - **Running, not standing:** he runs about 175 tiles along the trip-1 bridge, landing → box, while throwing a stick every ~44 ticks. The Wall stays 33+ tiles behind, and he takes 0 damage.
  - **Speed:** 6.6–9.5 tiles/s, likely from Hermes-type boots.
  - **Design rule:** the bridge built on trip 1 is both the travel route and the WoF runway. Nothing is laid at fight time.
- **WR dungeon phase** (dungeon_loot/reference.md, e18719c): not a bones farm. It's a ~128 s loot descent: Mechanic, 5 gold chests (Muramasa, Cobalt Shield, Recall ×6), and 31 bones mostly from a final skeleton pack, then 小退.
- **WoF site:** the hell cavern's shape sets the Wall's mouth height. Only some landings are fightable, so the hellevator column is chosen by predicted mouth fit.
- **2026-11-04 decision:** k_bones dropped. Nothing in our route uses Bone, and the step cost a median 24 min. It's replaced by the dungeon loot run, Cobalt Shield first. The route order's "+30 bones" no longer applies.

**2026-11-04, user ruling on the WoF runway:** "不要roofed吧，自然场地，建立合适高度的跑道" — no roof or ceiling cap. The runway is laid on natural terrain at a height where the mouth fits (campaign flag bridge_rise: rows up to 25 above the landing, descent capped at ~20). A w_shaft landing-finder bug (scored columns from row 980) was fixed in 8928c14.

**2026-11-04, user correction, supersedes dropping k_bones:** Skeletron is there to go down the dungeon, rescue the Mechanic and farm 30 Bones. Bones matter past the Wall (likely the Mechanical Skull for Skeletron Prime), so "nothing uses Bone" only held for a route ending at the Wall. Keep bones in the route, taken on the loot descent.

**2026-11-04, user direction, supersedes the parked dynamite leg and bow Skeletron:** explosives go back to the centre of the route, all bought or found in the run. See [[feedback-aggressive-wr-parity]]. Rich seeds are required for the money, so the three poor test seeds can't be the only bench.

**2026-11-05, user on the shaft and crystals:** the blasted shaft is the main thing; it may bend sideways to join side passages and reach chests, gems or crystals, but the baseline doesn't require that. Bomb against Dynamite is to be settled by search on cost and speed. Life Crystals aren't urgent, since a scripted pilot should avoid almost all damage.

**2026-11-10, user ruling on the pyramid item:** "通常来说沙暴瓶一定好于飞毯，一般看到飞毯可能会重开" — the Sandstorm in a Bottle is better than the Flying Carpet; a pyramid that gives the carpet usually means a reroll. The route keeps the bottle and the seed screen keeps requiring it. (Research had read both WRs as wearing a carpet from the pyramid; treat that identification as doubtful.) Shaft skills are built for the bottle kit (Cloud + Sandstorm double jumps, platforms), not carpet braking.

---
## reference-mutantpilot-mpc.md

MutantPilot: tModLoader mod that killed Fargo's Souls Mutant with 0 Hurt (Masochist 530 s; Legendary 755 s). Cloned at `third_party/MutantPilot`, notes in `docs/related_work.md`. The user calls it the MPC-beats-hard-boss reference (2026-11-08) and wants "interesting algorithms" borrowed. The video links weren't saved in the repo docs.

Ideas in `mod/MutantPilot/Common/Combat/`:
- A per-attack hazard forecast into a time-indexed spatial hash (TemporalBuckets).
- A fast player motion model, corrected online from predicted vs actual.
- Two-segment and sequence rollouts over 9 moves.
- Lexicographic safety: latest first hit, then cost.
- Dominance pruning, and a risk cache keyed by (state, tick).
- A rescue beam search (width 12, 3-tick segments) with a 16–256 ms budget when the normal 4–16 ms search finds a hit.
- Response forecasts for attacks that track the player, and a forecast audit against reality.

See [[feedback-dodge-is-mpc]].

---
## terraria-agent-vision.md

The user sees the boss/exploration scripts becoming a "growing" library — very complex and powerful — with the top-level LLM doing routing between tactics. Every mechanic speedrunners use has to be representable (dash shields, minecarts, minecart + jousting lance cheese, nurse healing, summons, etc.).

Priorities stated 2026-10-29:
- Complete the **Classic** speedrun end-to-end first; Master mode (user's preferred difficulty, "经典模式的流程有太多可以头铁冲过去的了") comes after.
- Scripts must be **equipment-aware** (act on actual gear, report what's missing) — more important than tuning edge scenarios like wind.
- Handle fights without a good platform.
- Keep a speedrun knowledge base (docs/kb on work/speedrun-kb) built from videos, wiki and the kernel.
- Render videos of flows (exploration, gathering, bosses) into `Terraria_Agent/videos/` periodically; user reviews occasionally and does **not** want to micromanage; Claude should review them too (frame checks).

2026-10-30: the user rejected the current campaign shape (hand-written 13-file route JSON, scripts retry blindly in-run, the LLM only patches code between failed runs). Wanted instead: parameterized scripts plus an LLM making **in-the-moment** decisions during the run: which script to call, which flow to take. Example: the top-level model decides which gear to build and sends the goal to a script, which gathers resources until the goal is met, then reports back.

**Why:** stated directly by the user while steering the project.

**How to apply:** prefer designs where tactics declare preconditions on gear/terrain and a router chooses; scripts take goals (items, counts, stop conditions) and return structured reports so the LLM decides mid-run, rather than growing fixed route files; don't ask the user for small decisions; when behavior changes a lot, refresh a batch of review videos. Related: [[terraria-headless-no-foreground]].

---
## terraria-headless-no-foreground.md

For Terraria_Agent, run game simulations on tModLoader dedicated servers (`-server -nosteam`, BossPilot HeadlessSim), in parallel, never as foreground GUI clients. Any window, Dock icon or native dialog (tML's fatal-error Cocoa box shows even from a server) that pops over the user's desktop is a regression.

**Why:** the user complained when a tML window/dialog came to the foreground ("现在又到前台了…请避免") and explicitly asked for parallel runs with the dedicated server as the kernel; visualization can come later and also in parallel.

**Update 2026-10-28 (later):** the user then said "后面你后台前台都可以测试" — foreground GUI testing is allowed now (e.g. for visual checks or recording). Still default to headless servers for bulk/parallel runs, and say when a window will appear.

**How to apply:** for bulk runs launch only headless servers with per-run save dirs and free ports; keep error dialogs suppressed; kill stuck servers with `kill -9` (a modal dialog blocks SIGTERM). Another agent tool (Verdent) may be working in the same repo and launching the GUI client — work in worktrees, don't touch its files, and say clearly which window came from whom. See [[terraria-agent-harness]].

Verdent's `scripts/run_trial.sh` (on main) runs `pkill -9 -f 'tModLoader.dll'` before/after every trial, killing every process whose command line contains that string. The harness therefore launches servers through the symlink `.runs/_kernel/BossPilotHeadless.dll`; also never put the literal "tModLoader.dll" in a shell command that parents a long run (e.g. a commit message in the same command) — the shell gets SIGKILLed. Unexplained `exited -9` with 0 rows can also mean the mod failed to load and the server idled until killed — check server.log for "An error occurred while loading BossPilot" (duplicate ModPlayer short names across plan folders did this once).

