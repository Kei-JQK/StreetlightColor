# Streetlight Color — 《The Long Drive》路灯颜色模组（RevaMP / BepInEx）

版本 **0.1.0** ｜ 目标：The Long Drive **beta 2024.11.26b_test** ＋ TLD RevaMP **0.69.5** ＋ BepInEx 5.4.23.5  
插件 GUID：`keijqk.streetlightcolor` ｜ 许可证：GPL-3.0

把公路两旁的路灯改成任意 RGB 颜色。灯泡、照在路面上的光、灯泡周围的光晕会一起变色；在
**Mods → Streetlight Color → Settings** 里直接输入三个 0–255 的数字即可，改完立刻生效，不用重启。

![效果对比](screenshots/comparison.png)

![设置页](screenshots/settings.png)

| 原版暖白 | 青色 0,200,255 | 红色 255,40,0 |
| --- | --- | --- |
| ![](screenshots/vanilla.png) | ![](screenshots/cyan.png) | ![](screenshots/red.png) |

---

## 1. 设置项

| 设置 | 作用 | 原版 | 默认 |
| --- | --- | --- | --- |
| `Enabled` | 整个模组开关；关掉后立即恢复游戏原来的路灯颜色 | 开 | 开 |
| `Red` | 路灯颜色的红色分量，0–255 | 231 | 231 |
| `Green` | 绿色分量，0–255 | 217 | 217 |
| `Blue` | 蓝色分量，0–255 | 171 | 171 |

默认 **231 / 217 / 171** 就是原版暖白（游戏里灯的颜色是 `0.906, 0.850, 0.671`），所以刚装好时画面
和原版一样，改了数字才会变。

常用颜色：

| 颜色 | R | G | B |
| --- | --- | --- | --- |
| 原版暖白 | 231 | 217 | 171 |
| 正白 | 255 | 255 | 255 |
| 青色 | 0 | 200 | 255 |
| 红色 | 255 | 40 | 0 |
| 绿色 | 0 | 255 | 60 |
| 蓝色 | 40 | 120 | 255 |
| 紫色 | 180 | 60 | 255 |

输入范围外的数字（比如 999、-5）会在应用时钳到 0–255，不会把灯弄坏；输入非数字时设置框会退回原值。

## 2. 怎么打开设置页

1. 主菜单点 **Mods**；
2. 打开 **Installed** 标签（或 **All mods**）；
3. 找到 **Streetlight Color**，点这一行的 **Settings**；
4. 在 **STREETLIGHT** 下面改 Blue / Green / Red，**回车**提交，光会立刻变色；
5. **Close** 关闭。

设置保存在 `BepInEx\config\keijqk.streetlightcolor.cfg`，也可以直接编辑这个文件；游戏里改完会马上写回。
数字设置故意没有加范围，这样 RevaMP 的设置卡会画**可输入的数字框**，而不是 `− 值 +` 步进器，方便一次输入
任意 0–255 的值（和 More Strength 的设置页同一个做法）。

## 3. 它改了什么

TEST 存档这张 2023 地形图里有 **54 盏**路灯，层级都是：

```
Map_Test(Clone)/.../villanyoszlop/villanyoszlop 1/Lamp/Spot Light
```

每盏灯由两部分组成：

- `Lamp/Spot Light` 上的 `UnityEngine.Light`：负责照到路面、路肩上的光；
- `Lamp` 上的灯泡网格，材质 `Izzo`：它的 HDR 自发光（原版约 `11.31, 9.10, 6.92`）被后期 Bloom
  放大成灯泡周围的光晕。

模组只写两个地方：

```
Light.color                  = 输入的 RGB
material._EmissionColor      = 原版自发光 × (输入的 RGB / 原版灯色)
```

第二个式子保证默认值下自发光和原版**逐通道完全一致**；换成自定义颜色时，灯泡仍保持原来的亮度级别，
所以青色、红色、紫色都能正常发光，不会变成灰蒙蒙的一团。

为了不误伤场景里其它也用 `Izzo` 材质的网格，模组给每盏灯的灯泡创建**私有材质副本**（`Izzo (Instance)`），
只改这些副本。没有 Harmony 补丁，不改游戏文件，不碰存档。

### 新路段 / 换图

- 每秒扫描一次场景里的 `Light`，发现还没记录的路灯就立刻上色；开车进入新路段时，新生成的路灯也会变色。
- 换图、读档、回主菜单后，旧对象会被清掉；`sceneLoaded` 回调会重建运行对象并重新找灯。
- 路灯被动态销毁时，字典会在下一次扫描时清掉空引用，不会报错。

### 关闭 / 恢复

把 `Enabled` 关掉后，所有已记录的路灯会立即恢复成**第一次看到它们时**的颜色和自发光；再打开会重新应用
当前 RGB。卸载模组后，游戏下次启动就是原版颜色（模组没有改任何游戏资源文件）。

## 4. 安装

已安装到：

```
F:\app\steam\steamapps\common\The Long Drive\BepInEx\plugins\StreetlightColor\StreetlightColor.dll
```

手动安装：把 `dist\StreetlightColor-0.1.0.zip` 解压到游戏根目录，得到
`BepInEx\plugins\StreetlightColor\StreetlightColor.dll`。也可以把 DLL 放进 `BepInEx\plugins\` 下任意
**一个**子文件夹。

> 不要同时放两份。BepInEx 遇到同 GUID 同版本会跳过其中一份，出问题时很难判断跑的是哪份。

依赖：BepInEx 5.4.x。RevaMP 不是硬依赖——没有 RevaMP 时，BepInEx 下也能用；有 RevaMP 时设置页就是上面
那张卡。

## 5. 怎么确认它在工作

进世界后看 `BepInEx\LogOutput.log`：

```
[Info   :Streetlight Color] Streetlight Color 0.1.0 loaded: RGB 0,200,255
[Info   :Streetlight Color] tracking 54 street lamps
[Info   :Streetlight Color] applied RGB 0,200,255 to 54 street lamps
```

- 只有 `loaded:` 而没有 `tracking`：还在主菜单，正常。
- 进了世界也没有 `tracking`：确认装的是这份 DLL，且地图里的路灯是 `villanyoszlop` 层级。
- 改了数字但画面没变：看 `applied RGB` 后面的数字是不是你输入的值，检查是不是改的这份 cfg。

## 6. 联机（RevaMP 多人）

这是**本地视觉模组**：

- 每个玩家只改自己屏幕上的路灯颜色，不发送任何网络消息；
- 不注册 RevaMP 的多人 API，不会被“必需模组”检查拦住，也不强制队友安装；
- 队友看到的是他们自己设置的颜色。想让大家画面一致，约好同一组 RGB 即可。

## 7. 已知限制

- 只认 `villanyoszlop` / `streetlight` / `lamp post` 这类路灯层级，或父对象叫 `Lamp` 且灯泡用 `Izzo`
  材质的灯；如果某个自定义地图的路灯换了整套 prefab 和材质名，需要按新层级补一条判断。
- 只改颜色，不改亮度、照射范围、阴影或闪烁；原版的 `intensity = 1.5`、`range = 20` 保持不变。
- 灯在白天被游戏关掉时也会被上色，但看不见；晚上打开就是设定颜色。
- 游戏更新重命名路灯 prefab 后可能需要重新编译/调整识别规则。

## 8. 重新编译

```
powershell -ExecutionPolicy Bypass -File build.ps1 -Deploy
```

- Windows 自带 `csc.exe`（.NET Framework 4.8，C# 5），不需要装 .NET SDK；
- 自动从 Steam 注册表/库列表找游戏目录，也可 `-GameDir "路径"`；
- 引用 `TheLongDrive_Data\Managed\` 的 `mscorlib.dll`、`netstandard.dll`、`System.Core.dll`、
  `Assembly-CSharp.dll`、`UnityEngine*.dll` 和 `BepInEx\core\BepInEx.dll`；
- 源码：`Plugin.cs`；诊断/截图用的测试插件在 `test\TestHarness.cs`（不分发）。

## 9. 卸载

删掉 `BepInEx\plugins\StreetlightColor` 文件夹；配置在
`BepInEx\config\keijqk.streetlightcolor.cfg`，可一并删除。

## 10. 发布到 RevaMP 模组列表（可选）

RevaMP 的模组列表读 `packaging/mods.json`（format 1）里的记录。要上架：

1. 把 `dist\StreetlightColor-0.1.0.zip` 作为 GitHub Release 的 asset 发出来（HTTPS 的 GitHub release asset）；
2. 向 `TLD-RevaMP/TLD-RevaMP` 的 `dev` 分支提 PR，在 `mods` 数组里加 `mods-entry.json` 里的那条；
3. `sha256` 是 **DLL** 的哈希，`size` 是 **zip** 的字节数，`file` 是 zip 内 DLL 路径。

## 11. AI 参与说明

代码与文档由 AI 助手参与完成；识别规则、默认颜色、设置页做法是在实际游戏里逐项验证后定下来的。上面
54 盏灯、材质名、自发光数值、关掉后恢复的值，都是运行时读出来的，不是推测。装之前建议通读约 340 行
源码，重点看它只写 `Light.color` 和私有材质副本的 `_EmissionColor`，没有 Harmony、没有网络、没有存档。
