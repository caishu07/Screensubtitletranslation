## 模型调用的三种模式：



1. 内置模式：彻底的傻瓜式，点击下载模型，等待hy2 1.8b下载完毕，点击开始翻译即可自动加载。
2. 本地服务模式：使用lmstudio加载模型，api地址内填入127.0.0.1:1234/v1，即可加载。
3. 在线服务模式：填入api地址和秘钥加载在线模型，要花钱。
4. 中日英之外其它语种（韩、法、德、俄、阿拉伯……）一样可以自动翻译，ocr语言包包含一百多国语言。

## Three Model Invocation Modes:

###

1. **Built-in Mode:** Completely plug-and-play. Just click to download the model, wait for the Hy2 1.8b download to finish, and click "Start Translation" to load it automatically.
2. **Local Server Mode:** Load the model using LM Studio, then enter `127.0.0.1:1234/v1` as the API address, and it will load successfully.
3. **Online Server Mode:** Enter the API address and secret key to load online models, which incurs a cost.
4. **Multilingual Support:** Languages other than Chinese, Japanese, and English (such as Korean, French, German, Russian, Arabic, etc.) can also be translated automatically, as the OCR language pack supports over 100 languages.

## 制作方式

gpt制作程序框架，dsh结合框架+百度开源的PaddleOCR项目制作程序本体，Qwen4.0max负责后期增添模型刷新功能和中英双语界面。

**Production Method**

GPT was used to build the program framework. DSH combined this framework with Baidu's open-source PaddleOCR project to develop the main program body. Qwen4.0-max was then responsible for the later-stage implementation of the model refresh feature and the bilingual Chinese-English interface.
