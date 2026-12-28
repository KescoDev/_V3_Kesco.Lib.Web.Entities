using System.Collections;
using System.Collections.Specialized;
using Kesco.Lib.Web.Config;

namespace Kesco.Lib.Web.Entities
{
    public abstract class ConfigBasedEntity : Entity
    {
        protected int clid;

        public ConfigBasedEntity(string id, string prefix) : base(id, prefix, Env.DBM_Config)
        {
            clid = int.Parse(id);
        }


        public void Populate(NameValueCollection settings, StringDictionary mapping)
        {
            //sKey - имя параметра в таблице Настройки
            string key; //имя свойства объекта

            foreach (string sKey in settings.Keys)
                if (mapping.ContainsKey(sKey))
                {
                    key = mapping[sKey];
                    props[key] = settings[sKey];
                }
            props[strPropUnavailable] = strValFalse;
        }


        protected abstract StringDictionary GetDefaultMapping();


        public override void Load()
        {
            var settings = new NameValueCollection();
            StringDictionary mapping = GetDefaultMapping();

            foreach (DictionaryEntry de in mapping) settings.Add((string) de.Key, "");

            Env.DBM_Config.LoadParameters(clid, settings);
            Populate(settings, mapping);

            props["unavailable"] = "1";
        }


        public override void Save()
        {
            var settings = new NameValueCollection();
            StringDictionary mapping = GetDefaultMapping();

            foreach (DictionaryEntry de in mapping)
                settings.Add((string) de.Key, GetProp((string) de.Value));

            Env.DBM_Config.SaveParameters(clid, settings);
        }
    }
}