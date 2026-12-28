using System;
using System.Collections;
using System.Collections.Specialized;
using System.Data;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Xml;

using Kesco.Lib.Web.DBManager;

using Convert = Kesco.Lib.Web.ConvertExtention.Convert;

namespace Kesco.Lib.Web.Entities
{
	public delegate string GetStringValue();


	public delegate void SetStringValue(string s);


	public class PropChangedEventArgs : EventArgs
	{
		private readonly string newValue;
		private readonly string oldValue;
		private readonly string propName;

		public PropChangedEventArgs(string propName, string oldValue, string newValue)
		{
			this.propName = propName;
			this.oldValue = oldValue;
			this.newValue = newValue;
		}

		public string PropName
		{
			get
			{
				return propName;
			}
		}

		public string OldValue
		{
			get
			{
				return oldValue;
			}
		}

		public string NewValue
		{
			get
			{
				return newValue;
			}
		}
	}


	public delegate void PropChangedEventHandler(object sender, PropChangedEventArgs e);


	public delegate void LoadDelegate();

	public class Entity
	{
		protected const string strPropID = "id";
		protected const string strPropLongLiver = "!!long-liver";
		protected const string strPropContextLiver = "context-liver";
		protected const string strPropUnavailable = "unavailable";

		protected const string strElEntity = "Entity";
		protected const string strElEntityAtrID = "id";
		protected const string strElProperty = "P";
		protected const string strElPropertyAtrKey = "k";
		protected const string strElPropertyAtrValue = "v";

		protected const string strValTrue = "1";
		protected const string strValFalse = "0";


		//TO DO: неправильное поведение - нужно считать изменения другим способом

		/// <summary>
		/// используется при генерации batch'ей на изм. данных, для подсчета сделанных изменений
		/// для определения есть ли в документе изменения в холостую генерится batch на сохранение и анализируется значение этой переменной
		/// </summary>
		protected int modifiedCounter;

		protected DBModule module;
		protected string prefix;

		/// <summary>
		/// Коллекция, содержащая пары: имя свойства объекта -- его значение в БД
		/// </summary>
		protected StringDictionary props;

		public Entity()
		{
		}


		public Entity(string id, string prefix, DBModule module)
		{
			ConstuctorFill(id, prefix, module);
		}

		public void ConstuctorFill(string id, string prefix, DBModule module)
		{
			this.module = module;
			this.prefix = prefix;

			string key = prefix + id;
			Hashtable contextDict = GetContextDict();

			if (contextDict.ContainsKey(key))
				props = (StringDictionary)contextDict[key];
			else
			{
				contextDict[key] = props = new StringDictionary();
				props.Add(strPropID, id);
				if (New)
					Init();
			}
		}

		public string _ID
		{
			get
			{
				return props[strPropID];
			}
		}


		public virtual StringDictionary TypeMapping
		{
			get
			{
				return null;
			}
		}

		public int ID
		{
			get
			{
				return int.Parse(_ID);
			}
		}

		public bool Unavailable
		{
			get
			{
				if (!props.ContainsKey(strPropUnavailable))
					Load();
				return props[strPropUnavailable].Equals(strValTrue);
			}
		}


		/// <summary>
		/// Признак сохранения объекта в XML, передаваемом клиенту и обратно на сервер
		/// </summary>
		public bool LongLiver
		{
			set
			{
				if (value)
					props[strPropLongLiver] = strValTrue;
				else
					props.Remove(strPropLongLiver);
			}
			get
			{
				return props[strPropLongLiver] == strValTrue;
			}
		}

		/// <summary>
		/// Признак сохранения объекта в контексте во время выполнения асинхронных операций
		/// </summary>
		protected bool ContextLiver
		{
			set
			{
				if (value)
					props[strPropContextLiver] = strValTrue;
				else
					props.Remove(strPropContextLiver);
			}
			get
			{
				return props[strPropContextLiver] == strValTrue;
			}
		}

		public virtual bool New
		{
			get
			{
				bool ret;
				bool idInt = true;
				int id = 0;
				try
				{
					id = ID;
				}
				catch
				{
					idInt = false;
				}

				ret = !(_ID.Length > 0 && (!idInt || idInt && ID > 0));

				return ret;
			}
		}


		/// <summary>
		/// Признак внесенных в сущность изменений
		/// </summary>
		public virtual bool IsModified
		{
			get
			{
				bool ret = false;
				foreach (DictionaryEntry p in props)
				{
					if (p.Key.ToString().Equals("textdoc"))
						continue;
					if (IsPropModified(p.Key.ToString()))
					{
						ret = true;
						break;
					}
				}

				return ret;
			}
		}

		/// <summary>
		/// !!!Не использовать!!!, т.к. происходит генерация запроса на сохранение
		/// </summary>
		public virtual bool Modified
		{
			get
			{
				modifiedCounter = 0;
				var w = new StringWriter();
				RenderCmdTextSave(w);
				return modifiedCounter > 0;
			}
		}


		public int ModifiedCounter
		{
			get
			{
				return modifiedCounter;
			}
		}

		public string SaveCommandText
		{
			get
			{
				var w = new StringWriter();
				RenderCmdTextSave(w);
				return w.ToString();
			}
		}

		public string DeleteCommandText
		{
			get
			{
				var w = new StringWriter();
				RenderCmdTextDelete(w);
				return w.ToString();
			}
		}


		public bool IsPropModified(string name)
		{
			if (!props.ContainsKey("@" + name))
				return false;
			if (!props.ContainsKey(name))
				return true;
			return !props["@" + name].Equals(props[name]);
		}


		/// <summary>
		/// Получение значения свойства объекта по его имени
		/// </summary>
		/// <param name="name">имя свойства</param>
		/// <returns>з-ние свойства</returns>
		public string GetProp(string name)
		{
			return GetProp(name, name, Load, true);
		}


		/// <summary>
		/// Получение значения свойства объекта по его имени. Флаг updatable определяет то,
		/// что свойство может быть загружено из БД - используется Load (возможно переопределенный).
		/// </summary>
		/// <param name="name">имя свойства</param>
		/// <param name="updatable">свойство м.б. обновлено из БД</param>
		/// <returns>з-ние свойства</returns>
		public string GetProp(string name, bool updatable)
		{
			return GetProp(name, name, Load, updatable);
		}


		/// <summary>
		/// Получение значения свойства. При отсутствии ключа в коллекции props выполняется попытка обновления свойств из БД посредством переданного делегата.
		/// </summary>
		/// <param name="name">имя свойства</param>
		/// <param name="load">метод, выполняющий загрузку свойств из БД</param>
		/// <returns>з-ние свойства</returns>
		public string GetProp(string name, Kesco.Lib.Web.Entities.LoadDelegate load)
		{
			return GetProp(name, name, load, true);
		}


		/// <summary>
		/// Получение значения свойства. При отсутствии ключа в коллекции props в зависимости от флага updatable
		/// для обновления свойств из БД используется делегат load.
		/// </summary>
		/// <param name="name">имя свойства</param>
		/// <param name="name2check">имя свойства (???)</param>
		/// <param name="load">метод, выполняющий загрузку свойств из БД</param>
		/// <param name="updatable">свойство м.б. обновлено из БД</param>
		/// <returns>з-ние свойства</returns>
		public string GetProp(string name, string name2check, Kesco.Lib.Web.Entities.LoadDelegate load, bool updatable)
		{
			if (props.ContainsKey("@" + name2check))
				return props["@" + name];

			if (!props.ContainsKey(name2check))
			{
				if (!New && updatable)
				{
					load(); // пытаемся загрузить
					if (!props.ContainsKey(name2check))
						return "";
				}
				else
					return "";
			}
			return props[name];
		}


		public void SetProp(string name, string value)
		{
			SetProp(name, true, value);
		}


		public void SetProp(string name, bool updatable, string value)
		{
			/*
					    value = X
					    p1		@p1
					    null	X
					    Y		X
					    X		null

					    if (props.ContainsKey(name))
					    {
						    if(props[name].Equals(value)) props.Remove("@"+name);
						    else  props["@"+name]=value;
					    }
					    else */
			string v = GetProp(name, updatable);
			if (!v.Equals(value))
			{
				props["@" + name] = value;
				if (props.ContainsKey(name) && props[name] == value)
					props.Remove("@" + name); //если новое значение соответствует оригинальному, затираем его
				OnPropChanged(new PropChangedEventArgs(name, v, value));
			}
		}


		public event PropChangedEventHandler PropChanged;


		protected void OnPropChanged(PropChangedEventArgs e)
		{
			if (PropChanged != null)
				PropChanged(this, e);
		}


		public StringCollection GetInsertedItems(string propertyName)
		{
			var col = new StringCollection();
			if (!props.ContainsKey("@" + propertyName))
				return col; //никаких изменений не внесено
			StringCollection nw = Convert.Str2Collection(props["@" + propertyName]);
			StringCollection ld =
			    Convert.Str2Collection(props.ContainsKey(propertyName)
						       ? props[propertyName]
						       : "");
			foreach (string id in nw)
				if (!ld.Contains(id))
					col.Add(id);
			return col;
		}


		public StringCollection GetDeletedItems(string propertyName)
		{
			var col = new StringCollection();
			if (!props.ContainsKey("@" + propertyName))
				return col; //никаких изменений не внесено
			StringCollection nw = Convert.Str2Collection(props["@" + propertyName]);
			StringCollection ld =
			    Convert.Str2Collection(props.ContainsKey(propertyName)
						       ? props[propertyName]
						       : "");
			foreach (string id in ld)
				if (!nw.Contains(id))
					col.Add(id);
			return col;
		}


		public string Serialize()
		{
			string s = "";
			foreach (DictionaryEntry de in props)
				s += (string)de.Key + "=" + HttpUtility.UrlEncode((string)de.Value, Encoding.Default) + "&";

			return s;
		}


		public void Deserialize(string s)
		{
			MatchCollection m = Regex.Matches(s, "(?<=\\?|&|^)([@a-z0-9]+)=([^&]{0,})(?=&|$)", RegexOptions.IgnoreCase);
			string key;
			string val;
			for (int i = 0; i < m.Count; i++)
			{
				key = m[i].Groups[1].Value;
				if (key.ToLower() == "id")
					continue;
				val = HttpUtility.UrlDecode(m[i].Groups[2].Value, Encoding.Default);

				props[key] = val;
			}
		}


		public virtual void Init()
		{
		}


		/// <summary>
		/// Базовый метод - подлежит переопределению в наследниках
		/// </summary>
		public virtual void Load()
		{
			props[strPropUnavailable] = strValTrue;
		}


		/// <summary>
		/// Распределение в соответствии с переданным маппингом данных по свойствам объекта
		/// </summary>
		/// <param name="row">строка данных объекта из БД</param>
		/// <param name="mapping">mapping данных из БД на свойства объекта</param>
		public void Populate(DataRow row, StringDictionary mapping)
		{
			foreach (DataColumn col in row.Table.Columns)
				if (mapping.ContainsKey(col.ColumnName))
				{
					string key = mapping[col.ColumnName];
					if (row.IsNull(col.ColumnName))
						props[key] = "";
					else
						props[key] = Convert.Object2Str(row[col.ColumnName]);
				}
			props[strPropUnavailable] = strValFalse;
		}

		/// <summary>
		/// Получение данных ячейки строки по названию колонки
		/// </summary>
		/// <param name="row">строка данных объекта из БД</param>
		/// <param name="columnName">Название ячейкми</param>
		public string GetCellValue(DataRow row, string columnName)
		{
			string res = "";

			if (row.Table.Columns.Contains(columnName))
			{
				DataColumn col = row.Table.Columns[columnName];

				res = row.IsNull(col.ColumnName)
					  ? ""
					  : Convert.Object2Str(row[col.ColumnName]);
			}

			return res;
		}

		/// <summary>
		/// Распределение в соотвветствии с переданным маппингом данных по свойствам объекта
		/// </summary>
		/// <param name="reader">DataReader с данными БД</param>
		/// <param name="mapping">mapping данных из БД на свойства объекта</param>
		public void Populate(IDataReader reader, StringDictionary mapping)
		{
			for (int i = 0; i < reader.FieldCount; i++)
				if (mapping.ContainsKey(reader.GetName(i)))
				{
					string key = mapping[reader.GetName(i)];
					if (reader.IsDBNull(i))
						props[key] = "";
					else
						props[key] = Convert.Object2Str(reader.GetValue(i));
				}
			props[strPropUnavailable] = strValFalse;
		}


		public virtual void Save()
		{
			string newID = module.ExecuteScalar(SaveCommandText);
			if (New)
				ChangeID(newID);
			ClearProps();
		}


		public virtual void Delete()
		{
			module.ExecuteScalar(DeleteCommandText);

			Hashtable contextDict = GetContextDict();
			contextDict.Remove(prefix + _ID);
			props = null;
		}


		public void SaveAs(string newID)
		{
			ChangeID(newID);
			Save();
		}


		protected virtual void RenderCmdTextSave(StringWriter w)
		{
			//w.Write("BEGIN TRAN");
			w.Write("\nDECLARE  @id int");

			if (Unavailable)
				RenderCmdTextInsert(w);
			else
			{
				w.Write("\nSET  @id={0}", _ID);
				RenderCmdTextUpdate(w);
			}
			w.Write("\n\nSELECT @id");
			//w.Write("\n\nCOMMIT TRAN");
		}


		protected virtual void RenderCmdTextInsert(StringWriter w)
		{
		}


		protected virtual void RenderCmdTextUpdate(StringWriter w)
		{
		}


		public void RenderCmdTextUpdate(StringWriter w, string table, ArrayList args, CmdParam key)
		{
			w.Write("\nUPDATE {0} SET", table);
			var last = (CmdParam)args[args.Count - 1];
			foreach (CmdParam arg in args)
			{
				w.Write("\n{0}={1}", arg.Name, arg.Value);
				if (arg != last)
					w.Write(",");
			}
			w.Write("\nWHERE {0}={1}", key.Name, key.Value);
		}


		public void RenderCmdTextInsert(StringWriter w, string table, ArrayList args)
		{
			var last = (CmdParam)args[args.Count - 1];

			w.Write("\nINSERT {0}(", table);
			foreach (CmdParam arg in args)
			{
				w.Write(arg.Name);
				if (arg != last)
					w.Write(",");
			}
			w.Write(")\nVALUES(");
			foreach (CmdParam arg in args)
			{
				w.Write(arg.Value);
				if (arg != last)
					w.Write(",");
			}
			w.Write(")");
		}


		public virtual void RenderCmdTextDelete(StringWriter w)
		{
		}


		protected void RenderCmdTextInsert(StringWriter w, string tableName)
		{
			int n = 0;
			int colpos = -1;
			int pos = w.GetStringBuilder().Length;

			w.Write("\nINSERT {0}(", tableName);
			colpos = w.GetStringBuilder().Length;
			w.Write("\n)VALUES(");
			RenderCmdTextInsertUpdateParameters(w, ref colpos, ref n);
			w.Write(")");
			w.Write("\nSET  @id=SCOPE_IDENTITY()");

			if (n > 0)
				modifiedCounter += n;
			else
				w.GetStringBuilder().Length = pos;
		}


		protected void RenderCmdTextUpdate(StringWriter w, string tableName, string pkName)
		{
			int n = 0;
			int colpos = -1;
			int pos = w.GetStringBuilder().Length;

			w.Write("\nUPDATE {0} SET", tableName);
			RenderCmdTextInsertUpdateParameters(w, ref colpos, ref n);
			w.Write("\nWHERE {0}={1}", pkName, _ID);

			if (n == 0)
				w.GetStringBuilder().Length = pos; //отменяем чего записали
			else
				modifiedCounter += n;
		}


		public static string GetSqlLiteral(string s)
		{
			return "N'" + s.Replace("'", "''") + "'";
		}


		public static string GetSqlLiteral(DateTime dt)
		{
			return dt == DateTime.MaxValue ? "NULL" : "'" + dt.ToString("yyyyMMdd HH:mm:ss") + "'";
		}


		public static string GetSqlLiteral(long l)
		{
			return l == long.MaxValue ? "NULL" : l.ToString();
		}


		public static string GetSqlLiteral(decimal d)
		{
			if (d == decimal.MaxValue)
				return "NULL";
			else
				return d.ToString("N", Convert.SqlLiteralDecimalFormat);
		}


		protected virtual void RenderCmdTextInsertUpdateParameters(StringWriter w, ref int colpos, ref int n)
		{
		}


		protected void RenderCmdTextParameter(StringWriter w, ref int colpos, ref int n, string column, string value)
		{
			RenderCmdTextParameter(w, ref colpos, ref n, column, value, "");
		}


		protected void RenderCmdTextParameter(StringWriter w, ref int colpos, ref int n, string column, string value,
						      string type)
		{
			StringBuilder b = w.GetStringBuilder();

			if (colpos > 0)
			{
				column = (n == 0 ? "" : ",") + "\n" + column;
				b.Insert(colpos, column);
				colpos += column.Length;

				if (n > 0)
					w.Write(",");
				w.Write("\n");
			}
			else
			{
				if (n > 0)
					w.Write(",");
				w.Write("\n");
				w.Write(column);
				w.Write("=");
			}

			switch (type)
			{
				case "dt":
					RenderSqlValueDate(w, value);
					break;
				case "st":
					RenderSqlValueText(w, value);
					break;
				default:
					RenderSqlValue(w, value);
					break;
			}

			n++;
		}


		protected void RenderSqlAssignment(StringWriter w, DictionaryEntry de)
		{
			RenderSqlColumn(w, de);
			w.Write("=");
			RenderSqlValue(w, de);
		}


		protected void RenderSqlColumn(StringWriter w, DictionaryEntry de)
		{
			var column = (string)de.Value;

			w.Write(column);
		}


		protected void RenderSqlValue(StringWriter w, DictionaryEntry de)
		{
			RenderSqlValue(w, de, null);
		}


		protected void RenderSqlValue(StringWriter w, DictionaryEntry de, object o)
		{
			var prop = (string)de.Key;
			var column = (string)de.Value;

			Type t = GetType();
			if (o != null)
				t = o.GetType();
			PropertyInfo pi = t.GetProperty("_" + prop,
							BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
			if (pi == null)
				throw new Exception(t + " doesn't contain property " + "_" + prop);

			var x = (string)pi.GetValue(o == null ? this : o, null);
			x = x == null ? "" : x;

			if (TypeMapping != null)
			{
				switch (TypeMapping[prop])
				{
					case "dt":
						RenderSqlValueDate(w, x);
						break;
					case "st":
						RenderSqlValueText(w, x);
						break;
					default:
						if (column.IndexOf("дата") == -1)
							RenderSqlValue(w, x);
						else
							RenderSqlValueDate(w, x);

						break;
				}
			}
			else
			{
				if (column.IndexOf("дата") == -1)
					RenderSqlValue(w, x);
				else
					RenderSqlValueDate(w, x);
			}
		}


		protected void RenderSqlValue(StringWriter w, string v)
		{
			if (v == null || v.Equals(""))
				w.Write("NULL");
			else
				w.Write(v);
		}


		protected void RenderSqlValueText(StringWriter w, string v)
		{
			if (v == null)
				w.Write("''");
			else
			{
				w.Write("N'" +
					v.Replace("'", "''") + "'");
			}
		}


		protected void RenderSqlValueDate(StringWriter w, string v)
		{
			if (v == null || v.Equals(""))
				w.Write("NULL");
			else
				w.Write("'" + Convert.Str2DateTime(v).ToString("yyyyMMdd HH:mm:ss") + "'");
		}


		public virtual void RenderCmdTextOnError(StringWriter w)
		{
			//w.Write("\nIF @@ERROR > 0 BEGIN ROLLBACK TRAN RETURN END");
			w.Write(
			    "\nIF @@ERROR > 0 BEGIN RAISERROR('При сохранении изменений в документе произошли ошибки, требуется проверка документа.',16,1) RETURN END");
		}


		public static string GetNewID()
		{
			int newID = 0;
			int x;
			Match m;
			var re = new Regex("-\\d+$");

			Hashtable ht = GetContextDict();

			foreach (DictionaryEntry de in ht)
				if ((m = re.Match((string)de.Key)).Success)
				{
					if (newID > (x = int.Parse(m.Value)))
						newID = x;
				}

			return (--newID).ToString();
		}


		public static Hashtable GetContextDict()
		{
			HttpContext context = HttpContext.Current;
			var contextDict = (Hashtable)context.Items["contextDict"];

			if (contextDict == null)
				context.Items["contextDict"] = contextDict = new Hashtable();
			return contextDict;
		}


		public static void SaveToXmlElement(XmlElement el)
		{
			Hashtable contextDict = GetContextDict();

			StringDictionary props;
			XmlDocument d = el.OwnerDocument;
			XmlElement contextXML = d.CreateElement("ContextXML");

			// Удаление из XML-представлений объектов
			XmlNodeList list = el.SelectNodes(strElEntity);
			for (int i = list.Count - 1; i >= 0; i--)
				el.RemoveChild(list[i]);

			foreach (DictionaryEntry de in contextDict)
			{
				props = (StringDictionary)de.Value;

				// Сохранение долгожителей в XML
				if (props.ContainsKey(strPropLongLiver))
				{
					XmlElement entity = d.CreateElement(strElEntity);
					el.AppendChild(entity);
					entity.SetAttribute(strElEntityAtrID, (string)de.Key);
					foreach (DictionaryEntry de2 in props)
						if (((string)de2.Key)[0] != '#')
						{
							XmlElement p = entity.OwnerDocument.CreateElement(strElProperty);
							p.SetAttribute(strElPropertyAtrKey, (string)de2.Key);
							p.SetAttribute(strElPropertyAtrValue, (string)de2.Value);
							entity.AppendChild(p);
						}
				}

				// Сохранение в XML помеченных объектов
				if (props.ContainsKey(strPropContextLiver))
				{
					XmlElement entity = d.CreateElement(strElEntity);
					contextXML.AppendChild(entity);
					entity.SetAttribute(strElEntityAtrID, (string)de.Key);
					foreach (DictionaryEntry de2 in props)
						if (((string)de2.Key)[0] != '#')
						{
							XmlElement p = entity.OwnerDocument.CreateElement(strElProperty);
							p.SetAttribute(strElPropertyAtrKey, (string)de2.Key);
							p.SetAttribute(strElPropertyAtrValue, (string)de2.Value);
							entity.AppendChild(p);
						}
				}
			}

			// Сохранение в контекст сформированного XML
			if (contextXML.ChildNodes.Count != 0)
				HttpContext.Current.Cache["contextXML"] = contextXML;
			else if (HttpContext.Current.Cache["contextXML"] != null)
				HttpContext.Current.Cache.Remove("contextXML");
		}


		public static void LoadFromXmlElement(XmlElement el)
		{
			Hashtable contextDict = GetContextDict();

			StringDictionary props;
			foreach (XmlElement entity in el.SelectNodes(strElEntity))
			{
				if (contextDict.ContainsKey(entity.GetAttribute(strElEntityAtrID)))
					props = (StringDictionary)contextDict[entity.GetAttribute(strElEntityAtrID)];
				else
					contextDict[entity.GetAttribute(strElEntityAtrID)] = (props = new StringDictionary());

				foreach (XmlElement p in entity.SelectNodes(strElProperty))
					props[p.GetAttribute(strElPropertyAtrKey)] = p.GetAttribute(strElPropertyAtrValue);
			}

			// Загрузка объектов из контекста
			var contextXML = (XmlElement)HttpContext.Current.Cache["contextXML"];
			if (contextXML != null)
			{
				foreach (XmlElement entity in contextXML.SelectNodes(strElEntity))
				{
					if (contextDict.ContainsKey(entity.GetAttribute(strElEntityAtrID)))
						props = (StringDictionary)contextDict[entity.GetAttribute(strElEntityAtrID)];
					else
						contextDict[entity.GetAttribute(strElEntityAtrID)] = (props = new StringDictionary());

					foreach (XmlElement p in entity.SelectNodes(strElProperty))
						props[p.GetAttribute(strElPropertyAtrKey)] = p.GetAttribute(strElPropertyAtrValue);

					entity.GetAttribute(strElEntityAtrID);
				}
			}
		}


		protected void ChangeID(string newID)
		{
			Hashtable contextDict = GetContextDict();

			contextDict.Remove(prefix + _ID);
			contextDict.Remove(prefix + newID);
			contextDict[prefix + newID] = props;
			//props.Clear(); сделано для SaveAs. При добавлении к печатной форме документа электронной формы, она сохранялась с пустыми полями
			//props.Add(strPropID,newID);
			props[strPropID] = newID;
		}


		public void ClearProps()
		{
			string id = props[strPropID];
			bool ll = LongLiver;

			props.Clear();

			props[strPropID] = id;
			if (ll)
				LongLiver = true;
		}


		public void RestoreProp(string name)
		{
			if (props.ContainsKey("@" + name))
				props.Remove("@" + name);
		}

		#region Nested type: CmdParam

		public class CmdParam
		{
			private readonly string name;

			private readonly string value;


			public CmdParam(string name, string value)
			{
				this.name = name;
				this.value = value;
			}

			public string Name
			{
				get
				{
					return name;
				}
			}

			public string Value
			{
				get
				{
					return value;
				}
			}
		}

		#endregion
	}
}