; slash用：ファイルSDKのFQ_IDがあれば参照し、未使用なら0として扱う。

#IF exists FQ_ID
SO_FILE_ID_ADDR EQU FQ_ID
#ELSE
SO_FILE_ID_ADDR EQU 0
#ENDIF
