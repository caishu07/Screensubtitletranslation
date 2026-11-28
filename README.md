# Screensubtitletranslation
Screen subtitle translation/屏幕选区翻译
<img width="1754" height="1852" alt="1" src="https://github.com/user-attachments/assets/3bf27b40-1ec9-45f5-bf33-2b01732ecc2a" />
<img width="1754" height="1852" alt="2" src="https://github.com/user-attachments/assets/5a2abdd3-5944-4c9b-a1ce-080b4603a5af" />
三种模式，1：内置模式，彻底的傻瓜式，选取默认内置模型hy mt2 1.8b，点击下载模型等待下载完毕，然后选择需要翻译的区域，最多框选八个区域，然后点开始翻译即可。
2：本地服务模式，使用lmstudio加载模型，把地址填入api地址再点击刷新模型即可选取模型；
3：在线服务模式，直接填入api地址和秘钥即可使用。
There are three modes available:
Built-in Mode: A completely foolproof approach. Simply select the default built-in model (hy mt2 1.8b), click to download the model, and wait for the download to complete. Then, select the areas you need to translate (up to 8 regions can be selected via box selection) and click "Start Translation".
Local Service Mode: Use LM Studio to load the model, enter the address into the API URL field, and click "Refresh Models" to select your model.
Online Service Mode: Just enter the API URL and API key to get started.
modle文件加内可以自由添加任意模型，ocr模式之外还有直接截图翻译模式，需添加视觉模型，本人推荐qwen3 vl 8b q4，大约6g显存占用，翻译效果极佳。
本人几乎纯外行，本软件使用gpt编辑最初框架，使用dsh结合框架+开源项目PaddleOCR生成最终可用主体，再用qwen4.0max进行功能打磨最终完善，笔记本3070显卡看视频实测，使用hymt2.01.8b模型可以几乎无延迟紧跟字幕翻译,针对可以窗口化运行的galgame或有字幕的老rpg游戏也可以做到无延迟翻译。
